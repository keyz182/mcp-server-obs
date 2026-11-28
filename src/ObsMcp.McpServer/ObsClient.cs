using Newtonsoft.Json.Linq;
using OBSWebsocketDotNet;

namespace Sbroenne.ObsMcp.McpServer;

/// <summary>
/// Wrapper around OBS WebSocket client providing a simplified interface.
/// </summary>
public class ObsClient : IDisposable
{
    private readonly IOBSWebsocket _obs;
    private bool _disposed;
    private ObsPlatform? _platform;
    private WindowCaptureBackend? _windowCaptureBackend;

    public ObsClient() : this(new OBSWebsocket())
    {
    }

    public ObsClient(IOBSWebsocket obs)
    {
        ArgumentNullException.ThrowIfNull(obs);
        _obs = obs;
    }

    public bool IsConnected => _obs.IsConnected;

    /// <summary>Platform OBS reported after connecting. Unknown until detection succeeds.</summary>
    public ObsPlatform Platform => _platform ?? ObsPlatform.Unknown;

    /// <summary>Human-readable OS description OBS reported (for example "Ubuntu 24.04 LTS").</summary>
    public string PlatformDescription { get; private set; } = string.Empty;

    public void Connect(string host, int port, string? password)
    {
        _platform = null;
        _windowCaptureBackend = null;
        PlatformDescription = string.Empty;

        var url = $"ws://{host}:{port}";
        var connected = new TaskCompletionSource<string?>(TaskCreationOptions.RunContinuationsAsynchronously);

        EventHandler connectedHandler = (_, _) => connected.TrySetResult(null);
        EventHandler<OBSWebsocketDotNet.Communication.ObsDisconnectionInfo> disconnectedHandler = (_, e) =>
        {
            connected.TrySetResult(e.DisconnectReason ?? $"CloseCode: {e.ObsCloseCode}");
        };

        _obs.Connected += connectedHandler;
        _obs.Disconnected += disconnectedHandler;

        try
        {
            _obs.ConnectAsync(url, password ?? "");

            string? error;
            try
            {
                error = connected.Task.WaitAsync(TimeSpan.FromSeconds(10)).GetAwaiter().GetResult();
            }
            catch (TimeoutException ex)
            {
                _obs.Disconnect();
                throw new InvalidOperationException("Connection timed out", ex);
            }

            if (error != null)
            {
                throw new InvalidOperationException($"Connection failed: {error}");
            }
        }
        finally
        {
            _obs.Connected -= connectedHandler;
            _obs.Disconnected -= disconnectedHandler;
        }

        try
        {
            DetectPlatform();
        }
        catch (Exception)
        {
            // The connection itself succeeded. GetWindowCaptureBackend retries detection
            // and reports the error to the caller if it still fails.
        }
    }

    /// <summary>
    /// Reads the platform from the OBS GetVersion response and stores it.
    /// </summary>
    public ObsPlatform DetectPlatform()
    {
        var version = _obs.GetVersion();
        PlatformDescription = version.PlatformDescription ?? string.Empty;
        _platform = ObsPlatformParser.Parse(version.Platform);
        _windowCaptureBackend = null;
        return _platform.Value;
    }

    /// <summary>
    /// Returns the window capture backend for the platform OBS runs on.
    /// On Linux, the available input kinds decide between X11 and Wayland (PipeWire).
    /// </summary>
    public WindowCaptureBackend GetWindowCaptureBackend()
    {
        if (_windowCaptureBackend != null)
        {
            return _windowCaptureBackend;
        }

        var platform = _platform ?? DetectPlatform();
        _windowCaptureBackend = platform switch
        {
            ObsPlatform.Windows => WindowCaptureBackend.Windows,
            ObsPlatform.MacOS => WindowCaptureBackend.Unsupported(WindowCaptureBackend.MacOSNotice),
            ObsPlatform.Linux => ResolveLinuxBackend(),
            _ => WindowCaptureBackend.Unsupported(WindowCaptureBackend.UnknownPlatformNotice)
        };
        return _windowCaptureBackend;
    }

    private WindowCaptureBackend ResolveLinuxBackend()
    {
        // OBS registers xcomposite_input only when it runs on X11, and PipeWire sources only when the
        // screencast portal is available. X11 wins when both exist. Among the PipeWire kinds, prefer the
        // window-specific source; OBS 33 on Wayland offers only the screen capture source, whose portal
        // dialog also lets the user pick a window.
        var kinds = _obs.GetInputKindList(true);
        if (kinds.Contains(WindowCaptureBackend.LinuxX11.InputKind!))
        {
            return WindowCaptureBackend.LinuxX11;
        }

        var pipeWireKind = WindowCaptureBackend.PipeWireInputKinds.FirstOrDefault(kinds.Contains);
        return pipeWireKind is null
            ? WindowCaptureBackend.Unsupported(WindowCaptureBackend.NoLinuxBackendNotice(kinds))
            : WindowCaptureBackend.LinuxWayland(pipeWireKind);
    }

    private string RequireWindowProperty()
    {
        var backend = GetWindowCaptureBackend();
        return backend.WindowPropertyName
            ?? throw new NotSupportedException(backend.Notice ?? WindowCaptureBackend.UnknownPlatformNotice);
    }

    public void Disconnect()
    {
        if (_obs.IsConnected)
        {
            _obs.Disconnect();
        }
    }

    // Recording operations
    public void StartRecording() => _obs.StartRecord();
    public string StopRecording() => _obs.StopRecord();
    public void PauseRecording() => _obs.PauseRecord();
    public void ResumeRecording() => _obs.ResumeRecord();

    public ObsRecordingStatus GetRecordingStatus()
    {
        var status = _obs.GetRecordStatus();
        return new ObsRecordingStatus
        {
            IsRecording = status.IsRecording,
            IsPaused = status.IsRecordingPaused,
            Timecode = status.RecordTimecode ?? "",
            DurationMs = status.RecordingDuration
        };
    }

    // Streaming operations
    public void StartStreaming() => _obs.StartStream();
    public void StopStreaming() => _obs.StopStream();

    public ObsStreamingStatus GetStreamingStatus()
    {
        var status = _obs.GetStreamStatus();
        return new ObsStreamingStatus
        {
            IsStreaming = status.IsActive,
            IsReconnecting = status.IsReconnecting,
            DurationMs = status.Duration,
            BytesSent = status.BytesSent
        };
    }

    // Scene operations
    public List<ObsSceneInfo> GetScenes()
    {
        var scenes = _obs.GetSceneList();
        var currentScene = scenes.CurrentProgramSceneName;
        return scenes.Scenes.Select((s, i) => new ObsSceneInfo
        {
            Name = s.Name,
            Index = int.TryParse(s.Index, out var idx) ? idx : i,
            IsCurrent = s.Name == currentScene
        }).ToList();
    }

    public string GetCurrentScene()
    {
        var scenes = _obs.GetSceneList();
        return scenes.CurrentProgramSceneName;
    }

    public void SetScene(string sceneName)
    {
        _obs.SetCurrentProgramScene(sceneName);
    }

    // Source operations
    public List<ObsSourceInfo> GetSources(string? sceneName = null)
    {
        var scene = sceneName ?? GetCurrentScene();
        var items = _obs.GetSceneItemList(scene);
        return items.Select(item =>
        {
            var enabled = true;
            try { enabled = _obs.GetSceneItemEnabled(scene, item.ItemId); } catch { }
            return new ObsSourceInfo
            {
                Name = item.SourceName,
                Kind = item.SourceType.ToString(),
                SceneItemId = item.ItemId,
                IsEnabled = enabled
            };
        }).ToList();
    }

    public WindowCaptureCreated AddWindowCapture(string sourceName, string? sceneName = null)
    {
        var backend = GetWindowCaptureBackend();
        if (backend.InputKind is null)
        {
            throw new InvalidOperationException(backend.Notice ?? WindowCaptureBackend.UnknownPlatformNotice);
        }

        var scene = sceneName ?? GetCurrentScene();
        var inputSettings = new JObject();

        var sceneItemId = _obs.CreateInput(scene, sourceName, backend.InputKind, inputSettings, true);
        if (backend.SupportsWindowSelection)
        {
            return new WindowCaptureCreated(sceneItemId, false, null);
        }

        // Wayland: OBS starts the screen-sharing portal request from the source's properties dialog.
        var dialogOpened = TryOpenPropertiesDialog(sourceName);
        var notice = dialogOpened
            ? WindowCaptureBackend.WaylandDialogOpenedNotice(backend.InputKind)
            : backend.Notice;
        return new WindowCaptureCreated(sceneItemId, dialogOpened, notice);
    }

    private bool TryOpenPropertiesDialog(string inputName)
    {
        try
        {
            _obs.OpenInputPropertiesDialog(inputName);
            return true;
        }
        catch (Exception)
        {
            // The source exists; the fallback notice tells the user to open its properties manually.
            return false;
        }
    }

    public List<ObsWindowInfo> ListWindows(string sourceName)
    {
        var windowProperty = RequireWindowProperty();
        var windows = new List<ObsWindowInfo>();

        try
        {
            // Use raw request to bypass obs-websocket-dotnet library bug
            // in GetInputPropertiesListPropertyItems which can't handle JArray response
            var requestData = new JObject
            {
                ["inputName"] = sourceName,
                ["propertyName"] = windowProperty
            };

            var response = _obs.SendRequest("GetInputPropertiesListPropertyItems", requestData);

            if (response != null)
            {
                var propertyItems = response["propertyItems"] as JArray;
                if (propertyItems != null)
                {
                    foreach (var item in propertyItems)
                    {
                        if (item is JObject jobj)
                        {
                            var name = jobj["itemName"]?.Value<string>() ?? "";
                            var value = jobj["itemValue"]?.Value<string>() ?? "";
                            var enabled = jobj["itemEnabled"]?.Value<bool>() ?? true;

                            if (!string.IsNullOrEmpty(value))
                            {
                                windows.Add(new ObsWindowInfo
                                {
                                    Name = name,
                                    Value = value,
                                    Enabled = enabled
                                });
                            }
                        }
                    }
                }
            }
        }
        catch (Exception ex)
        {
            // If raw request fails, try the library method as fallback
            try
            {
                var properties = _obs.GetInputPropertiesListPropertyItems(sourceName, windowProperty);

                foreach (var prop in properties)
                {
                    if (prop is JObject jobj)
                    {
                        var name = jobj["itemName"]?.Value<string>() ?? "";
                        var value = jobj["itemValue"]?.Value<string>() ?? "";
                        var enabled = jobj["itemEnabled"]?.Value<bool>() ?? true;

                        if (!string.IsNullOrEmpty(value))
                        {
                            windows.Add(new ObsWindowInfo
                            {
                                Name = name,
                                Value = value,
                                Enabled = enabled
                            });
                        }
                    }
                }
            }
            catch
            {
                // Both methods failed, throw the original error
                throw new InvalidOperationException($"Failed to list windows: {ex.Message}", ex);
            }
        }

        return windows;
    }

    public void SetWindowCapture(string sourceName, string windowValue)
    {
        var settings = new JObject
        {
            [RequireWindowProperty()] = windowValue
        };
        _obs.SetInputSettings(sourceName, settings);
    }

    public void RemoveSource(string sourceName, string? sceneName = null)
    {
        var scene = sceneName ?? GetCurrentScene();
        var items = _obs.GetSceneItemList(scene);
        var item = items.FirstOrDefault(i => i.SourceName == sourceName);
        if (item != null)
        {
            _obs.RemoveSceneItem(scene, item.ItemId);
        }
    }

    public void SetSourceEnabled(string sourceName, bool enabled, string? sceneName = null)
    {
        var scene = sceneName ?? GetCurrentScene();
        var items = _obs.GetSceneItemList(scene);
        var item = items.FirstOrDefault(i => i.SourceName == sourceName);
        if (item != null)
        {
            _obs.SetSceneItemEnabled(scene, item.ItemId, enabled);
        }
    }

    // Screenshot - saves to file
    public void SaveScreenshot(string filePath, string? sourceName, string imageFormat, int? width, int? height, int? quality)
    {
        var scene = sourceName ?? GetCurrentScene();
        // Use -1 to indicate source resolution (OBS default)
        var w = width ?? -1;
        var h = height ?? -1;
        var q = quality ?? -1;

        // Use SaveSourceScreenshot which saves directly to file
        _obs.SaveSourceScreenshot(scene, imageFormat, filePath, w, h, q);
    }

    // Performance stats
    public ObsPerformanceStats GetStats()
    {
        var stats = _obs.GetStats();
        return new ObsPerformanceStats
        {
            CpuUsage = stats.CpuUsage,
            MemoryUsage = stats.MemoryUsage,
            ActiveFps = stats.FPS,
            RenderTotalFrames = (int)stats.RenderTotalFrames,
            RenderSkippedFrames = (int)stats.RenderMissedFrames,
            OutputTotalFrames = (int)stats.OutputTotalFrames,
            OutputSkippedFrames = (int)stats.OutputSkippedFrames,
            AvailableDiskSpace = stats.FreeDiskSpace,
            AverageFrameRenderTime = stats.AverageFrameTime
        };
    }

    // Audio operations
    public List<ObsAudioInput> GetSpecialInputs()
    {
        var inputs = new List<ObsAudioInput>();
        var specialInputs = _obs.GetSpecialInputs();

        if (specialInputs.TryGetValue("desktop1", out var desktop1) && !string.IsNullOrEmpty(desktop1))
        {
            inputs.Add(new ObsAudioInput { Name = desktop1, Kind = "Desktop Audio" });
        }
        if (specialInputs.TryGetValue("desktop2", out var desktop2) && !string.IsNullOrEmpty(desktop2))
        {
            inputs.Add(new ObsAudioInput { Name = desktop2, Kind = "Desktop Audio 2" });
        }
        if (specialInputs.TryGetValue("mic1", out var mic1) && !string.IsNullOrEmpty(mic1))
        {
            inputs.Add(new ObsAudioInput { Name = mic1, Kind = "Mic/Aux" });
        }
        if (specialInputs.TryGetValue("mic2", out var mic2) && !string.IsNullOrEmpty(mic2))
        {
            inputs.Add(new ObsAudioInput { Name = mic2, Kind = "Mic/Aux 2" });
        }
        if (specialInputs.TryGetValue("mic3", out var mic3) && !string.IsNullOrEmpty(mic3))
        {
            inputs.Add(new ObsAudioInput { Name = mic3, Kind = "Mic/Aux 3" });
        }
        if (specialInputs.TryGetValue("mic4", out var mic4) && !string.IsNullOrEmpty(mic4))
        {
            inputs.Add(new ObsAudioInput { Name = mic4, Kind = "Mic/Aux 4" });
        }

        return inputs;
    }

    public bool GetInputMute(string inputName)
    {
        return _obs.GetInputMute(inputName);
    }

    public void SetInputMute(string inputName, bool muted)
    {
        _obs.SetInputMute(inputName, muted);
    }

    public (double mul, double db) GetInputVolume(string inputName)
    {
        var volume = _obs.GetInputVolume(inputName);
        return (volume.VolumeMul, volume.VolumeDb);
    }

    public void SetInputVolume(string inputName, double volumeMul)
    {
        _obs.SetInputVolume(inputName, (float)volumeMul, false);
    }

    // Recording settings
    public ObsRecordingSettings GetRecordingSettings()
    {
        return new ObsRecordingSettings
        {
            Format = GetRecordingFormatParameter().Value ?? "unknown",
            Quality = GetProfileParameterValue("RecQuality") ?? "unknown",
            Encoder = GetProfileParameterValue("RecEncoder") ?? "unknown",
            Path = GetProfileParameterValue("FilePath") ?? ""
        };
    }

    private string? GetProfileParameterValue(string parameterName)
    {
        var parameter = _obs.GetProfileParameter("SimpleOutput", parameterName)
            ?? throw new InvalidOperationException($"OBS returned an invalid recording setting for '{parameterName}'.");
        return parameter["parameterValue"]?.Value<string>()
            ?? parameter["defaultParameterValue"]?.Value<string>();
    }

    private (string Name, string? Value) GetRecordingFormatParameter()
    {
        var format = GetProfileParameterValue("RecFormat2");
        return !string.IsNullOrEmpty(format)
            ? ("RecFormat2", format)
            : ("RecFormat", GetProfileParameterValue("RecFormat"));
    }

    public void SetRecordingFormat(string format)
    {
        _obs.SetProfileParameter("SimpleOutput", GetRecordingFormatParameter().Name, format);
    }

    public void SetRecordingQuality(string quality)
    {
        _obs.SetProfileParameter("SimpleOutput", "RecQuality", quality);
    }

    public string GetRecordingDirectory()
    {
        return _obs.GetRecordDirectory();
    }

    public void SetRecordingDirectory(string directory)
    {
        _obs.SetRecordDirectory(directory);
    }

    public void Dispose()
    {
        if (!_disposed)
        {
            Disconnect();
            _disposed = true;
        }
    }
}

// DTOs - using init properties for test compatibility
public class ObsRecordingStatus
{
    public bool IsRecording { get; init; }
    public bool IsPaused { get; init; }
    public string Timecode { get; init; } = string.Empty;
    public long DurationMs { get; init; }
}

public class ObsStreamingStatus
{
    public bool IsStreaming { get; init; }
    public bool IsReconnecting { get; init; }
    public long DurationMs { get; init; }
    public long BytesSent { get; init; }
}

public class ObsSceneInfo
{
    public string Name { get; init; } = string.Empty;
    public int Index { get; init; }
    public bool IsCurrent { get; init; }
}

public class ObsSourceInfo
{
    public string Name { get; init; } = string.Empty;
    public string Kind { get; init; } = string.Empty;
    public int SceneItemId { get; init; }
    public bool IsEnabled { get; init; }
}

/// <summary>Result of creating a window capture source.</summary>
/// <param name="SceneItemId">Scene item ID that OBS returned.</param>
/// <param name="PropertiesDialogOpened">True when OBS opened the source's properties dialog (Wayland only).</param>
/// <param name="Notice">Instructions for the user when the window cannot be selected through the API, else null.</param>
public sealed record WindowCaptureCreated(int SceneItemId, bool PropertiesDialogOpened, string? Notice);

public class ObsWindowInfo
{
    public string Name { get; init; } = string.Empty;
    public string Value { get; init; } = string.Empty;
    public bool Enabled { get; init; }
}

public class ObsPerformanceStats
{
    public double CpuUsage { get; init; }
    public double MemoryUsage { get; init; }
    public double ActiveFps { get; init; }
    public int RenderTotalFrames { get; init; }
    public int RenderSkippedFrames { get; init; }
    public int OutputTotalFrames { get; init; }
    public int OutputSkippedFrames { get; init; }
    public double AvailableDiskSpace { get; init; }
    public double AverageFrameRenderTime { get; init; }
}

public class ObsRecordingSettings
{
    public string Format { get; init; } = string.Empty;
    public string Quality { get; init; } = string.Empty;
    public string Encoder { get; init; } = string.Empty;
    public string Path { get; init; } = string.Empty;
}

public class ObsAudioInput
{
    public string Name { get; init; } = string.Empty;
    public string Kind { get; init; } = string.Empty;
}

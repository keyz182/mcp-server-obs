using Moq;
using Newtonsoft.Json.Linq;
using OBSWebsocketDotNet;
using OBSWebsocketDotNet.Types;
using Xunit;

namespace Sbroenne.ObsMcp.McpServer.Tests;

public class WindowCaptureBackendTests
{
    private const string Scene = "Scene";
    private const string Source = "My Capture";

    [Theory]
    [InlineData("windows", ObsPlatform.Windows)]
    [InlineData("Windows", ObsPlatform.Windows)]
    [InlineData("macos", ObsPlatform.MacOS)]
    [InlineData("osx", ObsPlatform.MacOS)]
    [InlineData("ubuntu", ObsPlatform.Linux)]
    [InlineData("arch", ObsPlatform.Linux)]
    [InlineData("fedora", ObsPlatform.Linux)]
    [InlineData("", ObsPlatform.Unknown)]
    [InlineData(null, ObsPlatform.Unknown)]
    public void ParsePlatform_MapsObsPlatformField(string? platform, ObsPlatform expected)
    {
        Assert.Equal(expected, ObsPlatformParser.Parse(platform));
    }

    [Fact]
    public void Connect_StoresPlatformFromGetVersion()
    {
        var obs = CreateMock();
        obs.Setup(o => o.ConnectAsync("ws://localhost:4455", ""))
            .Callback(() => obs.Raise(o => o.Connected += null, EventArgs.Empty));
        obs.Setup(o => o.GetVersion()).Returns(Version("ubuntu", "Ubuntu 24.04 LTS"));
        using var client = new ObsClient(obs.Object);

        client.Connect("localhost", 4455, null);

        Assert.Equal(ObsPlatform.Linux, client.Platform);
        Assert.Equal("Ubuntu 24.04 LTS", client.PlatformDescription);
    }

    [Fact]
    public void Connect_SucceedsWhenPlatformDetectionFails()
    {
        var obs = CreateMock();
        obs.Setup(o => o.ConnectAsync("ws://localhost:4455", ""))
            .Callback(() => obs.Raise(o => o.Connected += null, EventArgs.Empty));
        obs.Setup(o => o.GetVersion()).Throws(new InvalidOperationException("boom"));
        using var client = new ObsClient(obs.Object);

        client.Connect("localhost", 4455, null);

        Assert.Equal(ObsPlatform.Unknown, client.Platform);
        var error = Assert.Throws<InvalidOperationException>(() => client.GetWindowCaptureBackend());
        Assert.Equal("boom", error.Message);
    }

    [Fact]
    public void Windows_UsesWindowCaptureWithoutQueryingInputKinds()
    {
        var obs = CreateMock("windows");
        obs.Setup(o => o.CreateInput(Scene, Source, "window_capture", It.IsAny<JObject>(), true)).Returns(7);
        obs.Setup(o => o.SetInputSettings(Source, It.Is<JObject>(s => (string?)s["window"] == "title:class:app.exe"), true));
        using var client = new ObsClient(obs.Object);

        Assert.Equal(new WindowCaptureCreated(7, false, null), client.AddWindowCapture(Source, Scene));
        client.SetWindowCapture(Source, "title:class:app.exe");

        Assert.Same(WindowCaptureBackend.Windows, client.GetWindowCaptureBackend());
        obs.Verify(o => o.GetInputKindList(It.IsAny<bool>()), Times.Never);
        obs.Verify(o => o.OpenInputPropertiesDialog(It.IsAny<string>()), Times.Never);
    }

    [Fact]
    public void Windows_ListWindowsRequestsWindowProperty()
    {
        var obs = CreateMock("windows");
        SetupListRequest(obs, "window", "Code.exe:Chrome_WidgetWin_1:Code.exe");
        using var client = new ObsClient(obs.Object);

        var windows = client.ListWindows(Source);

        Assert.Equal("Code.exe:Chrome_WidgetWin_1:Code.exe", Assert.Single(windows).Value);
    }

    [Fact]
    public void LinuxX11_UsesXcompositeAndCaptureWindowProperty()
    {
        var obs = CreateMock("ubuntu", "xcomposite_input", "pipewire-window-capture-source");
        obs.Setup(o => o.CreateInput(Scene, Source, "xcomposite_input", It.IsAny<JObject>(), true)).Returns(3);
        SetupListRequest(obs, "capture_window", "62914561\r\nTerminal\r\nkitty");
        obs.Setup(o => o.SetInputSettings(Source, It.Is<JObject>(s => (string?)s["capture_window"] == "62914561\r\nTerminal\r\nkitty"), true));
        using var client = new ObsClient(obs.Object);

        Assert.Equal(new WindowCaptureCreated(3, false, null), client.AddWindowCapture(Source, Scene));
        var window = Assert.Single(client.ListWindows(Source));
        client.SetWindowCapture(Source, window.Value);

        Assert.Same(WindowCaptureBackend.LinuxX11, client.GetWindowCaptureBackend());
        obs.Verify(o => o.SetInputSettings(Source, It.IsAny<JObject>(), true), Times.Once);
        obs.Verify(o => o.OpenInputPropertiesDialog(It.IsAny<string>()), Times.Never);
    }

    // Input kinds reported by OBS 33.0.1 on CachyOS with KDE Plasma (Wayland).
    private static readonly string[] Obs33WaylandKinds =
    [
        "image_source", "color_source", "slideshow", "alsa_input_capture", "jack_output_capture",
        "pipewire-camera-source", "pipewire-screen-capture-source", "pulse_input_capture",
        "pulse_output_capture", "v4l2_input", "browser_source", "ffmpeg_source", "text_ft2_source"
    ];

    [Fact]
    public void LinuxWayland_Obs33ScreenCaptureKind_SelectsPipeWireScreenCapture()
    {
        var obs = CreateMock("cachyos", Obs33WaylandKinds);
        obs.Setup(o => o.CreateInput(Scene, Source, "pipewire-screen-capture-source", It.IsAny<JObject>(), true)).Returns(5);
        obs.Setup(o => o.OpenInputPropertiesDialog(Source));
        using var client = new ObsClient(obs.Object);

        var created = client.AddWindowCapture(Source, Scene);
        var backend = client.GetWindowCaptureBackend();

        Assert.Equal(5, created.SceneItemId);
        Assert.True(created.PropertiesDialogOpened);
        Assert.Equal(WindowCaptureBackend.WaylandDialogOpenedNotice("pipewire-screen-capture-source"), created.Notice);
        Assert.Contains("opened its properties dialog", created.Notice);
        Assert.Contains("click \"Select ScreenCast\"", created.Notice);
        Assert.Contains("does not appear by itself", created.Notice);
        obs.Verify(o => o.OpenInputPropertiesDialog(Source), Times.Once);
        var listError = Assert.Throws<NotSupportedException>(() => client.ListWindows(Source));
        var setError = Assert.Throws<NotSupportedException>(() => client.SetWindowCapture(Source, "anything"));

        Assert.Equal(WindowCaptureBackend.LinuxWayland("pipewire-screen-capture-source"), backend);
        Assert.True(backend.CanCreateSource);
        Assert.False(backend.SupportsWindowSelection);
        Assert.Contains("'pipewire-screen-capture-source'", listError.Message);
        Assert.Contains("window (or a whole screen)", listError.Message);
        Assert.Contains("screen-sharing dialog", listError.Message);
        Assert.DoesNotContain("install", listError.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(listError.Message, setError.Message);
        obs.Verify(o => o.SendRequest(It.IsAny<string>(), It.IsAny<JObject>()), Times.Never);
    }

    [Fact]
    public void LinuxWayland_PrefersWindowKindWhenBothPipeWireKindsExist()
    {
        var obs = CreateMock("arch", "pipewire-screen-capture-source", "pipewire-window-capture-source");
        obs.Setup(o => o.CreateInput(Scene, Source, "pipewire-window-capture-source", It.IsAny<JObject>(), true)).Returns(6);
        obs.Setup(o => o.OpenInputPropertiesDialog(Source));
        using var client = new ObsClient(obs.Object);

        Assert.Equal(6, client.AddWindowCapture(Source, Scene).SceneItemId);

        var backend = client.GetWindowCaptureBackend();
        Assert.Equal("pipewire-window-capture-source", backend.InputKind);
        Assert.DoesNotContain("whole screen", backend.Notice);
    }

    [Fact]
    public void LinuxWayland_DialogFailureStillCreatesSourceWithFallbackNotice()
    {
        var obs = CreateMock("cachyos", Obs33WaylandKinds);
        obs.Setup(o => o.CreateInput(Scene, Source, "pipewire-screen-capture-source", It.IsAny<JObject>(), true)).Returns(9);
        obs.Setup(o => o.OpenInputPropertiesDialog(Source)).Throws(new InvalidOperationException("no UI"));
        using var client = new ObsClient(obs.Object);

        var created = client.AddWindowCapture(Source, Scene);

        Assert.Equal(9, created.SceneItemId);
        Assert.False(created.PropertiesDialogOpened);
        Assert.Equal(WindowCaptureBackend.WaylandNotice("pipewire-screen-capture-source"), created.Notice);
        obs.Verify(o => o.OpenInputPropertiesDialog(Source), Times.Once);
    }

    [Fact]
    public void LinuxX11_WinsOverPipeWire()
    {
        var obs = CreateMock("ubuntu", "pipewire-screen-capture-source", "xcomposite_input");
        using var client = new ObsClient(obs.Object);

        Assert.Same(WindowCaptureBackend.LinuxX11, client.GetWindowCaptureBackend());
    }

    [Fact]
    public void LinuxWithoutCaptureKinds_IsUnsupportedAndNamesReportedKinds()
    {
        var obs = CreateMock("fedora", "pipewire-camera-source", "browser_source", "ffmpeg_source");
        using var client = new ObsClient(obs.Object);

        var error = Assert.Throws<InvalidOperationException>(() => client.AddWindowCapture(Source, Scene));

        Assert.Equal(
            WindowCaptureBackend.NoLinuxBackendNotice(["pipewire-camera-source", "browser_source", "ffmpeg_source"]),
            error.Message);
        Assert.Contains("Input kinds reported by OBS: pipewire-camera-source, browser_source, ffmpeg_source.", error.Message);
        obs.Verify(o => o.CreateInput(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<JObject>(), It.IsAny<bool>()), Times.Never);
    }

    [Fact]
    public void MacOS_IsUnsupportedAndCreatesNothing()
    {
        var obs = CreateMock("macos");
        using var client = new ObsClient(obs.Object);

        var addError = Assert.Throws<InvalidOperationException>(() => client.AddWindowCapture(Source, Scene));
        var setError = Assert.Throws<NotSupportedException>(() => client.SetWindowCapture(Source, "x"));

        Assert.Equal(WindowCaptureBackend.MacOSNotice, addError.Message);
        Assert.Equal(WindowCaptureBackend.MacOSNotice, setError.Message);
        Assert.False(client.GetWindowCaptureBackend().CanCreateSource);
        obs.Verify(o => o.CreateInput(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<string>(), It.IsAny<JObject>(), It.IsAny<bool>()), Times.Never);
        obs.Verify(o => o.GetInputKindList(It.IsAny<bool>()), Times.Never);
    }

    [Fact]
    public void Backend_IsResolvedOnce()
    {
        var obs = CreateMock("ubuntu", "xcomposite_input");
        using var client = new ObsClient(obs.Object);

        client.GetWindowCaptureBackend();
        client.GetWindowCaptureBackend();

        obs.Verify(o => o.GetVersion(), Times.Once);
        obs.Verify(o => o.GetInputKindList(true), Times.Once);
    }

    private static Mock<IOBSWebsocket> CreateMock(string? platform = null, params string[] inputKinds)
    {
        var obs = new Mock<IOBSWebsocket>(MockBehavior.Strict);
        obs.SetupGet(o => o.IsConnected).Returns(false);
        if (platform != null)
        {
            obs.Setup(o => o.GetVersion()).Returns(Version(platform, platform));
            obs.Setup(o => o.GetInputKindList(true)).Returns(inputKinds.ToList());
        }
        return obs;
    }

    private static void SetupListRequest(Mock<IOBSWebsocket> obs, string propertyName, string value)
    {
        var response = new JObject
        {
            ["propertyItems"] = new JArray(new JObject
            {
                ["itemName"] = "Window",
                ["itemValue"] = value,
                ["itemEnabled"] = true
            })
        };
        obs.Setup(o => o.SendRequest(
                "GetInputPropertiesListPropertyItems",
                It.Is<JObject>(r => (string?)r["inputName"] == Source && (string?)r["propertyName"] == propertyName)))
            .Returns(response);
    }

    private static ObsVersion Version(string platform, string description)
    {
        return new ObsVersion(new JObject { ["platform"] = platform, ["platformDescription"] = description });
    }
}

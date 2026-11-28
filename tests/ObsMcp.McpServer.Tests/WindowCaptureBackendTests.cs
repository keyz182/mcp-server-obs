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

        Assert.Equal(7, client.AddWindowCapture(Source, Scene));
        client.SetWindowCapture(Source, "title:class:app.exe");

        Assert.Same(WindowCaptureBackend.Windows, client.GetWindowCaptureBackend());
        obs.Verify(o => o.GetInputKindList(It.IsAny<bool>()), Times.Never);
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

        Assert.Equal(3, client.AddWindowCapture(Source, Scene));
        var window = Assert.Single(client.ListWindows(Source));
        client.SetWindowCapture(Source, window.Value);

        Assert.Same(WindowCaptureBackend.LinuxX11, client.GetWindowCaptureBackend());
        obs.Verify(o => o.SetInputSettings(Source, It.IsAny<JObject>(), true), Times.Once);
    }

    [Fact]
    public void LinuxWayland_CreatesPipeWireSourceAndRejectsWindowSelection()
    {
        var obs = CreateMock("arch", "pipewire-screen-capture-source", "pipewire-window-capture-source");
        obs.Setup(o => o.CreateInput(Scene, Source, "pipewire-window-capture-source", It.IsAny<JObject>(), true)).Returns(5);
        using var client = new ObsClient(obs.Object);

        Assert.Equal(5, client.AddWindowCapture(Source, Scene));
        var backend = client.GetWindowCaptureBackend();
        var listError = Assert.Throws<NotSupportedException>(() => client.ListWindows(Source));
        var setError = Assert.Throws<NotSupportedException>(() => client.SetWindowCapture(Source, "anything"));

        Assert.Same(WindowCaptureBackend.LinuxWayland, backend);
        Assert.True(backend.CanCreateSource);
        Assert.False(backend.SupportsWindowSelection);
        Assert.Contains("screen-sharing dialog", listError.Message);
        Assert.Equal(listError.Message, setError.Message);
        obs.Verify(o => o.SendRequest(It.IsAny<string>(), It.IsAny<JObject>()), Times.Never);
    }

    [Fact]
    public void LinuxWithoutCaptureKinds_IsUnsupported()
    {
        var obs = CreateMock("fedora", "browser_source", "ffmpeg_source");
        using var client = new ObsClient(obs.Object);

        var error = Assert.Throws<InvalidOperationException>(() => client.AddWindowCapture(Source, Scene));

        Assert.Equal(WindowCaptureBackend.NoLinuxBackendNotice, error.Message);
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

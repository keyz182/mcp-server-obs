namespace Sbroenne.ObsMcp.McpServer;

/// <summary>
/// Operating system that OBS Studio reports through the WebSocket <c>GetVersion</c> request.
/// </summary>
public enum ObsPlatform
{
    /// <summary>Platform not detected yet, or OBS returned an empty value.</summary>
    Unknown,
    /// <summary>OBS reports "windows".</summary>
    Windows,
    /// <summary>OBS reports "macos" (or "osx" on older Qt builds).</summary>
    MacOS,
    /// <summary>
    /// Any other value. OBS reports the distribution ID here (for example "ubuntu", "arch" or "fedora").
    /// The available input kinds decide which window capture backend applies.
    /// </summary>
    Linux
}

public static class ObsPlatformParser
{
    /// <summary>
    /// Maps the <c>platform</c> field of the OBS <c>GetVersion</c> response to an <see cref="ObsPlatform"/>.
    /// </summary>
    public static ObsPlatform Parse(string? platform)
    {
        var value = platform?.Trim().ToLowerInvariant();
        return value switch
        {
            null or "" => ObsPlatform.Unknown,
            "windows" => ObsPlatform.Windows,
            "macos" or "osx" or "darwin" => ObsPlatform.MacOS,
            _ => ObsPlatform.Linux
        };
    }
}

/// <summary>
/// Describes how window capture works for the platform OBS runs on.
/// </summary>
/// <param name="Name">Display name of the backend.</param>
/// <param name="InputKind">OBS input kind to create, or null when this server cannot create a window capture source.</param>
/// <param name="WindowPropertyName">Input property that selects the window, or null when windows cannot be selected through the WebSocket API.</param>
/// <param name="Notice">Explanation shown to the user when window listing or selection is not available.</param>
public sealed record WindowCaptureBackend(string Name, string? InputKind, string? WindowPropertyName, string? Notice)
{
    /// <summary>PipeWire source that captures a single window. Not offered by every OBS build.</summary>
    public const string PipeWireWindowKind = "pipewire-window-capture-source";

    /// <summary>"Screen Capture (PipeWire)" source. The portal dialog offers both screens and windows.</summary>
    public const string PipeWireScreenKind = "pipewire-screen-capture-source";

    /// <summary>PipeWire input kinds this server can create, most specific first.</summary>
    public static readonly IReadOnlyList<string> PipeWireInputKinds = [PipeWireWindowKind, PipeWireScreenKind];

    public const string MacOSNotice =
        "Window capture is not supported on macOS by this server. OBS on macOS uses a different capture source " +
        "that this server does not configure. Add the capture source in OBS manually.";

    public const string UnknownPlatformNotice =
        "OBS did not report which operating system it runs on, so window capture cannot be configured.";

    /// <summary>Windows: Window Capture source, selected through its "window" property.</summary>
    public static readonly WindowCaptureBackend Windows = new("Windows", "window_capture", "window", null);

    /// <summary>Linux on X11: XComposite window capture source.</summary>
    public static readonly WindowCaptureBackend LinuxX11 = new("Linux (X11)", "xcomposite_input", "capture_window", null);

    /// <summary>
    /// Linux on Wayland: a PipeWire capture source. The window is selected in the desktop portal dialog.
    /// </summary>
    /// <param name="inputKind">The PipeWire input kind that OBS reported.</param>
    public static WindowCaptureBackend LinuxWayland(string inputKind) =>
        new("Linux (Wayland/PipeWire)", inputKind, null, WaylandNotice(inputKind));

    // Known limitation on Wayland: for a PipeWire source created over obs-websocket, OBS does not show the
    // screen-sharing picker by itself. The user opens it from the source's properties dialog.
    private static string PickerChoice(string inputKind) =>
        inputKind == PipeWireScreenKind ? "window (or a whole screen)" : "window";

    private static string PickerButton(string inputKind) =>
        inputKind == PipeWireScreenKind ? "\"Select ScreenCast\"" : "the source's select button";

    /// <summary>
    /// Message when the Wayland source exists but OBS did not open its properties dialog,
    /// and for ListWindows/SetWindowCapture on Wayland.
    /// </summary>
    public static string WaylandNotice(string inputKind)
    {
        return
            $"OBS is running on Linux with Wayland and uses the PipeWire capture source '{inputKind}'. Wayland " +
            "does not let OBS list windows, so ListWindows and SetWindowCapture are not available. Known " +
            "limitation: the screen-sharing picker does not appear by itself for sources created through this " +
            "server. Ask the user to open the source's properties in OBS on the computer that runs OBS, click " +
            $"{PickerButton(inputKind)}, and choose the {PickerChoice(inputKind)} in the screen-sharing dialog. " +
            "Confirm with the user that the right window is selected before you start recording.";
    }

    /// <summary>
    /// Message for a new Wayland capture source after OBS opened its properties dialog.
    /// </summary>
    public static string WaylandDialogOpenedNotice(string inputKind)
    {
        return
            $"OBS created the PipeWire capture source '{inputKind}' and opened its properties dialog on the " +
            "computer that runs OBS. Known limitation on Wayland: the screen-sharing picker does not appear by " +
            $"itself for sources created this way. Ask the user to click {PickerButton(inputKind)} in that " +
            $"properties dialog and choose the {PickerChoice(inputKind)} in the screen-sharing dialog. Wayland " +
            "does not let OBS list windows, so ListWindows and SetWindowCapture are not available. Confirm with " +
            "the user that the right window is selected before you start recording.";
    }

    public static string NoLinuxBackendNotice(IReadOnlyCollection<string> reportedKinds)
    {
        var reported = reportedKinds.Count == 0 ? "(none)" : string.Join(", ", reportedKinds);
        return
            "OBS on this Linux system reports no supported capture source: none of 'xcomposite_input' (X11), " +
            $"'{PipeWireWindowKind}' or '{PipeWireScreenKind}' (PipeWire) is available. Input kinds reported by " +
            $"OBS: {reported}. On Wayland, PipeWire capture needs PipeWire and xdg-desktop-portal with a backend " +
            "for your desktop; OBS detects them when it starts.";
    }

    /// <summary>True when this server can create a window capture source.</summary>
    public bool CanCreateSource => InputKind is not null;

    /// <summary>True when windows can be listed and selected through the WebSocket API.</summary>
    public bool SupportsWindowSelection => WindowPropertyName is not null;

    public static WindowCaptureBackend Unsupported(string notice) => new("Unsupported", null, null, notice);
}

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
    public const string WaylandNotice =
        "OBS is running on Linux with Wayland. Wayland does not let OBS list windows, so ListWindows and " +
        "SetWindowCapture are not available. The window is chosen in the desktop's screen-sharing dialog " +
        "(xdg-desktop-portal) on the computer that runs OBS. Ask the user to pick the window there. If no dialog " +
        "appears, the user can open the source's properties in OBS and select the window. Confirm with the user " +
        "that a window is selected before you start recording.";

    public const string MacOSNotice =
        "Window capture is not supported on macOS by this server. OBS on macOS uses a different capture source " +
        "that this server does not configure. Add the capture source in OBS manually.";

    public const string NoLinuxBackendNotice =
        "OBS on this Linux system has no supported window capture source: neither 'xcomposite_input' (X11) nor " +
        "'pipewire-window-capture-source' (PipeWire) is available. On Wayland, make sure PipeWire and " +
        "xdg-desktop-portal are installed and running, then restart OBS.";

    public const string UnknownPlatformNotice =
        "OBS did not report which operating system it runs on, so window capture cannot be configured.";

    /// <summary>Windows: Window Capture source, selected through its "window" property.</summary>
    public static readonly WindowCaptureBackend Windows = new("Windows", "window_capture", "window", null);

    /// <summary>Linux on X11: XComposite window capture source.</summary>
    public static readonly WindowCaptureBackend LinuxX11 = new("Linux (X11)", "xcomposite_input", "capture_window", null);

    /// <summary>Linux on Wayland: PipeWire window capture; the window is selected in the portal dialog.</summary>
    public static readonly WindowCaptureBackend LinuxWayland =
        new("Linux (Wayland/PipeWire)", "pipewire-window-capture-source", null, WaylandNotice);

    /// <summary>True when this server can create a window capture source.</summary>
    public bool CanCreateSource => InputKind is not null;

    /// <summary>True when windows can be listed and selected through the WebSocket API.</summary>
    public bool SupportsWindowSelection => WindowPropertyName is not null;

    public static WindowCaptureBackend Unsupported(string notice) => new("Unsupported", null, null, notice);
}

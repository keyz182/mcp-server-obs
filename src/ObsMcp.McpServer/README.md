# OBS MCP Server

A .NET 10 MCP (Model Context Protocol) server for controlling OBS Studio. This server can be used standalone with any MCP-compatible client or as part of the VS Code extension.

> **Platform:** Windows and Linux. Window capture on Linux Wayland uses the desktop's screen-sharing dialog, so windows cannot be listed or selected through the server there. macOS is not tested, and window capture is not supported there. See [Window Capture Workflow](#window-capture-workflow).

## Features

- Connect to OBS Studio via WebSocket
- Control recording (start, stop, pause, resume)
- Control streaming (start, stop)
- Manage scenes and sources
- Window capture with programmatic window selection
- Screenshot capture

## Building

### Prerequisites

- **Windows 10/11 or Linux**
- [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0)
- [OBS Studio](https://obsproject.com/) with WebSocket server enabled

### Build Commands

```shell
# Build the project
dotnet build

# Run the server (stdio transport)
dotnet run

# Publish a framework-dependent build that runs on Windows and Linux
dotnet publish -c Release -o publish
```

## Standalone Usage with MCP Clients

You can use this MCP server with any MCP-compatible client (Claude Desktop, VS Code with GitHub Copilot, Cursor, Windsurf, etc.) by adding it to your MCP configuration file.

### Configuration File Locations

| Client | Configuration Path |
|--------|-------------------|
| Claude Desktop (Windows) | `%APPDATA%\Claude\claude_desktop_config.json` |
| VS Code / GitHub Copilot | `.vscode/mcp.json` in your workspace or user settings |
| Cursor | `~/.cursor/mcp.json` |
| Windsurf | `~/.codeium/windsurf/mcp_config.json` |
| Other MCP clients | Check your client's documentation |

### VS Code mcp.json Configuration

VS Code supports the `servers` and `inputs` sections below. Claude Desktop, Cursor, and Windsurf use `mcpServers`; see the repository README for that configuration. In VS Code, `inputs` prompts you for configurable values when the server starts:

| Input ID | Description |
|----------|-------------|
| `obs-server-path` | Path where you built or installed the server executable |
| `obs-project-path` | Path to your cloned repository (for development) |
| `obs-password` | Your OBS WebSocket password (stored securely) |

#### Option 1: Using Published Executable (Recommended)

```json
{
  "inputs": [
    {
      "id": "obs-server-path",
      "type": "promptString",
      "description": "Path to the published OBS MCP server folder"
    },
    {
      "id": "obs-password",
      "type": "promptString",
      "description": "OBS WebSocket password",
      "password": true
    }
  ],
  "servers": {
    "obs": {
      "command": "dotnet",
      "args": ["${input:obs-server-path}/Sbroenne.ObsMcp.McpServer.dll"],
      "env": {
        "OBS_HOST": "localhost",
        "OBS_PORT": "4455",
        "OBS_PASSWORD": "${input:obs-password}"
      }
    }
  }
}
```

#### Option 2: Using dotnet run (Development)

Build the project before using this configuration. `--no-build` prevents build output from interfering with MCP messages.

```json
{
  "inputs": [
    {
      "id": "obs-project-path",
      "type": "promptString",
      "description": "Path to the mcp-server-obs repository"
    },
    {
      "id": "obs-password",
      "type": "promptString",
      "description": "OBS WebSocket password",
      "password": true
    }
  ],
  "servers": {
    "obs": {
      "command": "dotnet",
      "args": [
        "run",
        "--no-build",
        "--no-launch-profile",
        "--project",
        "${input:obs-project-path}/src/ObsMcp.McpServer/ObsMcp.McpServer.csproj"
      ],
      "env": {
        "OBS_HOST": "localhost",
        "OBS_PORT": "4455",
        "OBS_PASSWORD": "${input:obs-password}"
      }
    }
  }
}
```

After saving your configuration, restart your MCP client for the changes to take effect.

> **Note:** Use forward slashes (`/`) in paths. JSON requires escaping backslashes (`\\`), so forward slashes are simpler.

## Environment Variables

The server supports the following environment variables for connection configuration:

| Variable | Default | Description |
|----------|---------|-------------|
| `OBS_HOST` | `localhost` | OBS WebSocket host address |
| `OBS_PORT` | `4455` | OBS WebSocket port number |
| `OBS_PASSWORD` | *(none)* | OBS WebSocket password |

These can be set:
- In the `env` block of your `mcp.json` configuration (recommended)
- As system environment variables
- Passed directly to `obs_connection(action: Connect)` (overrides environment variables)

## Available Tools

The server provides 7 resource-based tools with action enums:

| Tool | Actions | Description |
|------|---------|-------------|
| `obs_connection` | `Connect`, `Disconnect`, `GetStatus`, `GetStats` | Connection management |
| `obs_recording` | `Start`, `Stop`, `Pause`, `Resume`, `GetStatus`, `GetSettings`, `SetFormat`, `SetQuality`, `SetPath`, `GetPath` | Recording control |
| `obs_streaming` | `Start`, `Stop`, `GetStatus` | Streaming control |
| `obs_scene` | `List`, `GetCurrent`, `Set`, `ListSources` | Scene management |
| `obs_source` | `AddWindowCapture`, `ListWindows`, `SetWindowCapture`, `Remove`, `SetEnabled` | Source management |
| `obs_audio` | `GetInputs`, `Mute`, `Unmute`, `GetMuteState`, `SetVolume`, `GetVolume`, `MuteAll`, `UnmuteAll` | Audio control |
| `obs_media` | `SaveScreenshot` | Screenshots |

The server uses MCP SDK 2.2.0 and supports MCP revision `2026-07-28` as well as earlier initialization-handshake clients. Tool failures retain their `Error: ...` text and return `isError: true`. Prompts and Markdown guide resources are also available through MCP.

## Window Capture Workflow

The primary use case is recording specific application windows. Follow these steps:

1. **Connect to OBS**:
   ```
   obs_connection(action: Connect, host: "localhost", port: 4455, password: "your_password")
   ```

2. **Add a window capture source**:
   ```
   obs_source(action: AddWindowCapture, sourceName: "My Capture")
   ```

3. **List available windows**:
   ```
   obs_source(action: ListWindows, sourceName: "My Capture")
   ```
   Returns:
   ```
   1. [Code.exe]: Visual Studio Code
      Value: Code.exe:Chrome_WidgetWin_1:Code.exe
   2. [chrome.exe]: Google Chrome
      Value: chrome.exe:Chrome_WidgetWin_1:chrome.exe
   ```

4. **Select the window to capture**:
   ```
   obs_source(action: SetWindowCapture, sourceName: "My Capture", windowValue: "Code.exe:Chrome_WidgetWin_1:Code.exe")
   ```

5. **Start recording**:
   ```
   obs_recording(action: Start)
   ```

The server asks OBS which OS it runs on and picks the capture source to match:

| OBS runs on | Capture source | Steps 3 and 4 |
|-------------|----------------|---------------|
| Windows | `window_capture` (window values look like the example above) | Supported |
| Linux, X11 | `xcomposite_input` (selected through the `capture_window` property) | Supported |
| Linux, Wayland | `pipewire-window-capture-source` if offered, otherwise `pipewire-screen-capture-source` (the only PipeWire capture source that OBS 33.0.1 on KDE Plasma offers) | Not available. `AddWindowCapture` opens the new source's properties dialog in OBS. **Known limitation:** the screen-sharing picker does not appear by itself for sources created this way, so the user clicks **Select ScreenCast** in that dialog and picks the window. If OBS cannot open the dialog, `AddWindowCapture` still succeeds and tells the user to open the source's properties. `ListWindows` returns this instruction, and `SetWindowCapture` returns an error. |
| macOS | None | `AddWindowCapture` returns an error. |

On Linux, the server picks X11 when OBS offers `xcomposite_input`, and otherwise the first PipeWire kind OBS reports, in the order above. If OBS offers none of them, `AddWindowCapture` returns an error that lists the input kinds OBS reported. If OBS runs as an X11 application inside a Wayland session, only XWayland windows appear in the list.

## OBS WebSocket Setup

1. Open OBS Studio
2. Go to **Tools → WebSocket Server Settings**
3. Enable **WebSocket server**
4. Note the port (default: 4455)
5. If authentication is enabled, note the password

## Project Structure

```
ObsMcp.McpServer/
├── Program.cs                 # Entry point, MCP server configuration
├── ObsClient.cs               # OBS WebSocket client wrapper
├── WindowCaptureBackend.cs    # Platform detection and per-OS window capture settings
├── Tools/
│   ├── ObsConnectionTool.cs   # obs_connection tool (Connect, Disconnect, GetStatus, GetStats)
│   ├── ObsRecordingTool.cs    # obs_recording tool (Start, Stop, Pause, Resume, etc.)
│   ├── ObsStreamingTool.cs    # obs_streaming tool (Start, Stop, GetStatus)
│   ├── ObsSceneTool.cs        # obs_scene tool (List, GetCurrent, Set, ListSources)
│   ├── ObsSourceTool.cs       # obs_source tool (AddWindowCapture, ListWindows, etc.)
│   ├── ObsAudioTool.cs        # obs_audio tool (Mute, Unmute, SetVolume, etc.)
│   ├── ObsToolResult.cs       # MCP success/error response formatting
│   └── ObsMediaTool.cs        # obs_media tool (SaveScreenshot)
└── README.md                  # This file
```

## Dependencies

- [ModelContextProtocol](https://www.nuget.org/packages/ModelContextProtocol) 2.2.0 - MCP SDK for .NET
- [obs-websocket-dotnet](https://www.nuget.org/packages/obs-websocket-dotnet) 5.7.0 - OBS WebSocket client

## License

MIT

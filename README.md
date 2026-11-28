# OBS Studio MCP Server

[![VS Code Marketplace](https://img.shields.io/visual-studio-marketplace/v/sbroenne.obs-mcp?label=VS%20Code%20Marketplace&logo=visualstudiocode)](https://marketplace.visualstudio.com/items?itemName=sbroenne.obs-mcp)
[![Installs](https://img.shields.io/visual-studio-marketplace/i/sbroenne.obs-mcp?label=Installs&logo=visualstudiocode)](https://marketplace.visualstudio.com/items?itemName=sbroenne.obs-mcp)
[![GitHub Downloads](https://img.shields.io/github/downloads/sbroenne/mcp-server-obs/total?label=GitHub%20Downloads&logo=github)](https://github.com/sbroenne/mcp-server-obs/releases)
[![License: MIT](https://img.shields.io/badge/License-MIT-yellow.svg)](https://opensource.org/licenses/MIT)

A .NET 10 MCP (Model Context Protocol) server for controlling OBS Studio. Use it standalone with any MCP client or via the included VS Code extension.

> ⚠️ **This project is in active development.** APIs and features may change.

> **Platform:** Windows and Linux. macOS is not tested, and window capture is not supported there.

## Platform Support

The server talks to OBS through the OBS WebSocket API, which works on every OS that OBS supports. Only window capture depends on the OS. The server asks OBS which OS it runs on after it connects, and uses the matching capture source:

| OBS runs on | Capture source | ListWindows / SetWindowCapture |
|-------------|----------------|--------------------------------|
| Windows | Window Capture (`window_capture`) | Supported |
| Linux, X11 | Window Capture (Xcomposite) (`xcomposite_input`) | Supported |
| Linux, Wayland | Screen Capture (PipeWire) (`pipewire-screen-capture-source`), or `pipewire-window-capture-source` when OBS offers it | Not available. Click **Select ScreenCast** in the source's properties dialog in OBS and choose the window there (see below). |
| macOS | Not supported | Not supported. Add the capture source in OBS manually. |

Linux notes:

- Wayland does not let applications list other windows. `AddWindowCapture` creates a PipeWire source and opens its properties dialog in OBS. Some OBS builds, for example OBS 33.0.1 on KDE Plasma, offer only Screen Capture (PipeWire) (`pipewire-screen-capture-source`), which can capture a window or a whole screen. The server uses `pipewire-window-capture-source` instead when OBS offers it.
- **Known limitation on Wayland:** the screen-sharing picker does not appear by itself for a source created through the server. Click **Select ScreenCast** in the source's properties dialog, then choose the window in the picker. If the properties dialog is not open, open the source's properties in OBS first. Check the window before you start recording.
- If OBS runs as an X11 application inside a Wayland session (for example with `QT_QPA_PLATFORM=xcb`), OBS offers the Xcomposite source. `ListWindows` then shows only X11 (XWayland) windows, not native Wayland windows.
- PipeWire capture needs PipeWire and `xdg-desktop-portal` with a backend for your desktop.
- The server detects the OS that OBS reports, not the OS of the MCP client. This matters when `OBS_HOST` points to another computer.

## Runtime and MCP Compatibility

- Uses .NET 10 with the stable MCP C# SDK 2.2.0 and OBS WebSocket library 5.7.0.
- Supports the current MCP revision (`2026-07-28`) and earlier clients using the initialization handshake.
- Preserves all seven tool names and audio-muted-by-default recording behavior.
- Failed tool calls include the existing error message and set the MCP `isError` flag.
- Recording format settings use the current OBS setting (`RecFormat2`) with compatibility for older OBS versions.
- The VS Code extension acquires .NET 10 automatically and uses that runtime to start the bundled server.

## Features

Control OBS Studio through AI assistants (GitHub Copilot, Claude, etc.):

- **Recording**: Start, stop, pause, resume, configure format/quality (audio muted by default)
- **Streaming**: Start, stop, monitor status
- **Scenes**: List and switch scenes
- **Sources**: Add window captures, manage visibility
- **Audio**: Mute/unmute inputs, control volume (desktop audio, mic)
- **Window Capture**: Programmatically select windows to record (Windows and Linux X11; see [Platform Support](#platform-support))
- **Media**: Screenshots

## Installation

### VS Code / VS Code Insiders (Recommended)

Install directly from the VS Code Marketplace:

[![Install in VS Code](https://img.shields.io/badge/VS%20Code-Install%20Extension-blue?logo=visualstudiocode)](https://marketplace.visualstudio.com/items?itemName=sbroenne.obs-mcp)

1. Open VS Code
2. Go to Extensions (`Ctrl+Shift+X`)
3. Search for **"OBS Studio MCP Server"**
4. Click **Install**

Or run: `code --install-extension sbroenne.obs-mcp`

### Other MCP Clients (Claude Desktop, Cursor, Windsurf, etc.)

Download from [GitHub Releases](https://github.com/sbroenne/mcp-server-obs/releases):

| Download | Description |
|----------|-------------|
| `obs-mcp-server-*.zip` | Requires [.NET 10 Runtime](https://dotnet.microsoft.com/download/dotnet/10.0) |

The zip is a framework-dependent build that runs on Windows and Linux. Extract it and add it to your MCP client config. The examples use a Windows path. On Linux, use the absolute path to the extracted DLL, for example `/home/you/tools/obs-mcp-server/Sbroenne.ObsMcp.McpServer.dll`. For VS Code, use the following `mcp.json` format:

```json
{
  "servers": {
    "obs": {
      "command": "dotnet",
      "args": ["C:/Tools/obs-mcp-server/Sbroenne.ObsMcp.McpServer.dll"],
      "env": {
        "OBS_HOST": "${input:obs_host}",
        "OBS_PORT": "${input:obs_port}",
        "OBS_PASSWORD": "${input:obs_password}"
      }
    }
  },
  "inputs": [
    {
      "id": "obs_host",
      "type": "promptString",
      "description": "OBS WebSocket host",
      "default": "localhost"
    },
    {
      "id": "obs_port",
      "type": "promptString",
      "description": "OBS WebSocket port",
      "default": "4455"
    },
    {
      "id": "obs_password",
      "type": "promptString",
      "description": "OBS WebSocket password",
      "password": true
    }
  ]
}
```

**Config file locations:**
| Client | Path |
|--------|------|
| Claude Desktop (Windows) | `%APPDATA%\Claude\claude_desktop_config.json` |
| Cursor | `~/.cursor/mcp.json` |
| Windsurf | `~/.codeium/windsurf/mcp_config.json` |

Claude Desktop, Cursor, and Windsurf use `mcpServers` rather than VS Code's `servers` and `inputs` format. For example:

```json
{
  "mcpServers": {
    "obs": {
      "command": "dotnet",
      "args": ["C:\\Tools\\obs-mcp-server\\Sbroenne.ObsMcp.McpServer.dll"],
      "env": {
        "OBS_HOST": "localhost",
        "OBS_PORT": "4455",
        "OBS_PASSWORD": "your-obs-websocket-password"
      }
    }
  }
}
```

Keep configurations containing passwords private and out of source control.

## Prerequisites

1. **OBS Studio** - Download from [obsproject.com](https://obsproject.com/) or install your Linux distribution's package
2. **OBS WebSocket** - Built into OBS Studio 28.0+
3. **.NET 10 Runtime** - Only for the standalone zip. The VS Code extension installs it automatically.
4. **Linux with Wayland only** - PipeWire and `xdg-desktop-portal` for window capture

### Enable OBS WebSocket

1. Open OBS Studio
2. Go to **Tools** → **WebSocket Server Settings**
3. Enable **WebSocket server**
4. Note the port (default: `4455`) and password
5. Click **Apply**

## Available Tools

| Tool | Actions |
|------|---------|
| `obs_connection` | Connect, Disconnect, GetStatus, GetStats |
| `obs_recording` | Start, Stop, Pause, Resume, GetStatus, GetSettings, SetFormat, SetQuality, SetPath, GetPath |
| `obs_streaming` | Start, Stop, GetStatus |
| `obs_scene` | List, GetCurrent, Set, ListSources |
| `obs_source` | AddWindowCapture, ListWindows, SetWindowCapture, Remove, SetEnabled |
| `obs_audio` | GetInputs, Mute, Unmute, GetMuteState, SetVolume, GetVolume, MuteAll, UnmuteAll |
| `obs_media` | SaveScreenshot |

> **Note:** Recording starts with audio **muted** by default. Use `muteAudio=false` to include audio.

## Quick Start: Record a Window

> **Important**: Without a capture source, recordings will be BLACK!

1. **Connect**: `obs_connection(action: Connect)`
2. **Add source**: `obs_source(action: AddWindowCapture, sourceName: "My Capture")`
3. **List windows**: `obs_source(action: ListWindows, sourceName: "My Capture")`
4. **Select window**: `obs_source(action: SetWindowCapture, sourceName: "My Capture", windowValue: "...")`
5. **Record**: `obs_recording(action: Start)` or `obs_recording(action: Start, path: "C:/Videos")` (Linux: `path: "/home/you/Videos"`)

On Linux with Wayland, skip steps 3 and 4. Click **Select ScreenCast** in the source's properties dialog in OBS and pick the window instead.

Or just ask your AI assistant: *"Record VS Code in OBS"*

## Development

### Build & Test

Use the .NET 10 SDK. `global.json` accepts stable .NET 10 SDK updates without switching to a newer major version.

```shell
# Build
dotnet build

# Run unit tests (no OBS required)
dotnet test --filter "Category!=Integration"

# Run integration tests (requires OBS with .env configured)
dotnet test --filter "Category=Integration"

# Compile and test the VS Code wrapper
npm ci --prefix vscode-extension
npm test --prefix vscode-extension
```

The tests that do not require OBS cover tool schemas, failures, prompts, resources, and actual server processes with current and earlier MCP clients. The OBS integration tests require a running OBS instance and fail if it is unavailable.

Pull requests run the server build, tests, standalone publish, and VS Code packaging on Windows. The server build and the tests that do not need OBS also run on Ubuntu. Dependabot checks NuGet, npm, and GitHub Actions updates weekly.

### Project Structure

```
mcp-server-obs/
├── src/ObsMcp.McpServer/       # .NET 10 MCP Server
│   └── Tools/                  # 7 resource-based tools
├── tests/                      # Unit & integration tests
├── vscode-extension/           # VS Code extension wrapper
└── .github/workflows/          # Release automation
```

### Release

- **MCP Server**: Push tag `mcp-v1.0.0` → Builds standalone zips
- **VS Code Extension**: Push tag `vscode-v1.0.0` → Builds .vsix + publishes to Marketplace

## License

MIT

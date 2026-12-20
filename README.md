# Smart Vehicle Access

Smart Vehicle Access is a native Windows application for managing vehicle entry at controlled sites. The desktop client is written in **C#** using **WPF** and targets Windows x64. It runs without a browser, Node.js or a local web server.

## Development status

The desktop application is under development. It provides a navigation shell, local configuration and views for equipment, access requests, vehicle history and violations. Unconnected data sources have no sample traffic or simulated equipment readings.

## Planned integration

An external authorization system will submit access requests. The application will match those requests with physical gate feedback and license plates recognized by Hikvision ANPR cameras. A controller acknowledgement alone will not confirm that a gate opened.

Hardware support, authenticated external APIs, account management and operational audit storage are pending implementation and validation in C#. This version is not ready to operate physical gates.

## Open in Visual Studio

Open [SmartVehicleAccess.sln](SmartVehicleAccess.sln) on Windows x64. Use Visual Studio with .NET 10 support and the **.NET desktop development**, **Desktop development with C++** and **Python development** workloads. Include the Windows SDK and a Python 3.10+ interpreter. Select Debug or Release, x64, and set SmartVehicleAccess as the startup project. Press F5.

| Project | Purpose |
| --- | --- |
| [SmartVehicleAccess](src/Desktop) | C# WPF desktop executable, settings, inventory, SVG sources, compiled vector data and icon |
| [PlateKey](src/Native) | Standalone C++17 command-line utility for comparing ASCII plate keys. Removes spaces and hyphens and rejects unsupported characters. No access decisions. |
| [Quality](tools/Quality) | Python standard-library checks for assets, project XML, prompt history and optional native CLI tests |
| [prompts](prompts) | Numbered user requirements and follow-up requests, including historical web requirements |

The C++ and Python projects run independently. The desktop application does not invoke them. Settings and equipment inventory are stored per Windows user in LocalAppData under Smart Vehicle Access. Do not commit operational files.

### Command line

Run these commands at the repository root. The desktop build needs the .NET 10 SDK on Windows. The final command also requires a Release x64 build of PlateKey from Visual Studio.

```powershell
dotnet build src/Desktop/SmartVehicleAccess.csproj -c Release -p:Platform=x64
dotnet src/Desktop/bin/x64/Release/net10.0-windows/SmartVehicleAccess.dll --check
python tools/Quality/check.py
python tools/Quality/check.py --native src/Native/bin/x64/Release/PlateKey.exe
```

The optional PowerShell scripts in src/Desktop reproduce the earlier Windows .NET Framework packaging flow. The Visual Studio build uses the SDK project. Lucide artwork is covered by [its included license](src/Desktop/Lucide-LICENSE.txt).

© 2026 Smart Vehicle Access. All rights reserved.

# Smart Vehicle Access

Smart Vehicle Access is a native Windows application for managing vehicle entry at controlled sites. The desktop client is written in **C#** using **WPF** and targets Windows x64. It runs without a browser, Node.js or a local web server.

## Development status

The desktop application is under development. It provides a navigation shell, local configuration and views for equipment, access requests, vehicle history and violations. Unconnected data sources have no sample traffic or simulated equipment readings.

## Planned integration

An external authorization system will submit access requests. The application will match those requests with physical gate feedback and license plates recognized by Hikvision ANPR cameras. A controller acknowledgement alone will not confirm that a gate opened.

Hardware support, authenticated external APIs, account management and operational audit storage are pending implementation and validation in C#. This version is not ready to operate physical gates.

This public repository contains project information only.

© 2026 Smart Vehicle Access. All rights reserved.

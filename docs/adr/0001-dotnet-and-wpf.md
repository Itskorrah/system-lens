# 1. C#, .NET 10 and WPF

Accepted, December 2026.

## Context

SystemLens needs deep access to Windows, a desktop interface with tables and accessibility, low overhead, and a build that contributors can set up quickly.

## Decision

Use C# on .NET 10, which has long-term support, with WPF for the interface.

## Why

- Win32, WMI, the event log and WinRT can be called directly, without a bridge between languages.
- One language covers the whole product. The only tool to install is the .NET SDK, without administrator rights.
- WPF has virtualised tables, UI Automation and per-monitor scaling built in. It can also draw its own windows to an image, which makes design review and screenshots repeatable.
- Release builds are plain folders. They need no installer and no package identity.

## Alternatives

- **WinUI 3** looks more current, but unpackaged apps need its extra runtime, and it has no built-in data table.
- **Tauri with Rust** gives smaller downloads and fast native code. It needs three toolchains, and every Windows feature has to cross between the web page and Rust.
- **Electron** uses too much memory for a tool that measures memory.

## Consequences

- WPF cannot be trimmed or compiled ahead of time, so a self-contained download is large (tens of megabytes) and the first start takes a few seconds.
- The look of Windows 11 controls has to be designed here. That suits the product, but it is our work to maintain.

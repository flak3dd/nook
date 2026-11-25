#!/usr/bin/env python3
"""Run terminal security regression tests without WPF, a vault, or launching child processes."""
from pathlib import Path
import os
import shutil
import subprocess

ROOT = Path(__file__).resolve().parents[2]
HERE = Path(__file__).resolve().parent
OUT = ROOT / ".work" / "nook-blockers" / "terminal" / "safety-tests"
OUT.mkdir(parents=True, exist_ok=True)
source = (ROOT / "windows/Nook.App/Interop/WindowsAutoTypeAndQr.cs").read_text()

def between(start: str, end: str) -> str:
    return source[source.index(start):source.index(end)]

autotype = between("internal static class WindowsAutoTypeService", "internal static class WindowsQrTotpImporter")
terminal = between("internal static class WindowsTerminalLauncher", "internal static class WindowsPromptHelper")
# The fail-closed implementation must not regain a native input-injection entry point.
if "DllImport" in autotype or "extern " in autotype:
    raise SystemExit("Unsafe native auto-type entry point detected")
for relative_path, method in (
    ("windows/Nook.App/MainWindow.NotesEditor.cs", "LaunchFolderTerminal"),
    ("windows-portable/Nook.Portable.App/PortableMainWindow.NotesEditor.cs", "LaunchPortableFolderTerminal"),
):
    editor = (ROOT / relative_path).read_text()
    body = editor.split("private void " + method + "(string folder)", 1)[1].split("\n    }", 1)[0]
    if "WindowsTerminalLauncher.FolderDisabledMessage" not in body or any(
        token in body for token in ("Process.Start", "LaunchCommand", "LaunchFolder(", "ProcessStartInfo")
    ):
        raise SystemExit(f"{method} is not fail-closed")
desktop_editor = (ROOT / "windows/Nook.App/MainWindow.NotesEditor.cs").read_text()
auto_button = desktop_editor.split('MakeActionButton("⌨ Auto-Type"', 1)[1].split(
    '}, true, WindowsAutoTypeService.DisabledMessage)', 1)[0]
portable_overlay = (ROOT / "windows-portable/Nook.Portable.App/PortableMainWindow.Overlays.cs").read_text()
portable_auto = portable_overlay.split("private void AutoTypeUnavailable()", 1)[1].split("\n    }", 1)[0]
for body in (auto_button, portable_auto):
    if "WindowsAutoTypeService.DisabledMessage" not in body or any(
        token in body for token in ("HidePanel", "ExecuteStepsAsync", "Auto-Typed", "SendInput")
    ):
        raise SystemExit("Auto-type UI is not fail-closed")
(OUT / "ProductionLogic.cs").write_text(
    "using Nook.Core.Services;\nnamespace Nook.App.Interop;\n" + autotype + terminal
)
shutil.copyfile(HERE / "TerminalSafetyTests.cs", OUT / "TerminalSafetyTests.cs")
(OUT / "TerminalSafetyTests.csproj").write_text(
    '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><OutputType>Exe</OutputType>'
    '<TargetFramework>net10.0</TargetFramework><ImplicitUsings>enable</ImplicitUsings>'
    '<Nullable>enable</Nullable></PropertyGroup></Project>\n'
)
(OUT / "NuGet.Config").write_text(
    '<?xml version="1.0" encoding="utf-8"?><configuration><packageSources><clear />'
    '</packageSources></configuration>\n'
)
env = os.environ.copy()
env["DOTNET_CLI_HOME"] = str(OUT / "dotnet-home")
env["DOTNET_SKIP_FIRST_TIME_EXPERIENCE"] = "1"
env["DOTNET_CLI_TELEMETRY_OPTOUT"] = "1"
env["DOTNET_EnableDiagnostics"] = "0"
env["MSBUILDDISABLENODEREUSE"] = "1"
project = OUT / "TerminalSafetyTests.csproj"
subprocess.run(["dotnet", "restore", str(project), "--configfile", str(OUT / "NuGet.Config")], env=env, check=True)
subprocess.run(["dotnet", "build", str(project), "--no-restore", "-p:UseSharedCompilation=false", "-v", "quiet"], env=env, check=True)
subprocess.run(["dotnet", "run", "--project", str(project), "--no-restore", "--no-build"], env=env, check=True)

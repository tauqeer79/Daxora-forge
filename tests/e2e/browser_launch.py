"""Shared Playwright launcher for the two signed-in acceptance suites."""
import os
from pathlib import Path

def launch_browser(playwright):
    chromium = playwright.chromium
    override = os.environ.get("PLAYWRIGHT_CHROMIUM_EXECUTABLE")
    if override:
        return chromium.launch(executable_path=override)
    if os.name == "nt":
        for channel, relative in (("chrome", "Google/Chrome/Application/chrome.exe"),
                                  ("msedge", "Microsoft/Edge/Application/msedge.exe")):
            for root in ("ProgramFiles", "ProgramFiles(x86)", "LOCALAPPDATA"):
                folder = os.environ.get(root)
                if folder and (Path(folder) / relative).is_file():
                    return chromium.launch(channel=channel)
    return chromium.launch()

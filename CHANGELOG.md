# Release history

Newest version first. Downloads are on the [releases page](https://github.com/burbahgit/LoadBar/releases).

## 1.1

LoadBar is a small, free and open-source program for Windows 11. It shows how busy your processor, memory and graphics card are, right in the taskbar, so you don't have to open Task Manager to check.

When your PC slows down, click it to see which apps are using the most, with names and short explanations instead of only file names. It needs no installer and no administrator rights, and it sends no data by itself.

This is the first version in this repository. Changes made before it were not recorded here.

### Features

- CPU, RAM and GPU load in the Windows 11 taskbar, each with a line for the last 60 seconds.
- Values turn orange at 80%. If CPU or RAM stays at 92% or more for 30 seconds, the background fills and you get one notification.
- A detail panel with 60-second charts and the heaviest apps, sorted by CPU, RAM or GPU.
- Clearer app names: Windows services appear by name instead of `svchost.exe`, common Windows processes get a short explanation, and embedded web views count towards the app that opened them.
- Publisher, location and starting program for each app, with actions to open its folder, search the web or copy the details.
- Settings for showing GPU, load warnings, starting with Windows and updating every 1, 2 or 5 seconds.
- A floating strip for when the taskbar position does not work.
- Light and dark themes that follow Windows.

### Fixed since the source was first published on 25 December 2026

- The app list no longer shows 0% CPU for every app when the panel first opens. It shows "Measuring…" until the values are ready.
- Clicking a load warning now opens the panel, sorted by CPU or RAM.
- Load warnings name the right app when LoadBar updates every 5 seconds.

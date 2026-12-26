# LoadBar

LoadBar is a small, free and open-source program for Windows 11. It shows how busy your processor, memory and graphics card are, right in the taskbar, so you don't have to open Task Manager to check.

When your PC slows down, click it to see which apps are using the most, with names and short explanations instead of only file names. It needs no installer and no administrator rights, and it sends no data by itself.

**[Download for Windows 11](https://github.com/burbahgit/LoadBar/releases/latest)** · [How to install](#install) · [Release history](https://github.com/burbahgit/LoadBar/blob/main/CHANGELOG.md) · [Türkçe](README.tr.md)

![The strip when calm, busy and under sustained load, in dark and light themes](docs/strip.png)

<picture>
  <source media="(prefers-color-scheme: light)" srcset="docs/panel-light.png">
  <img src="docs/panel-dark.png" width="408" alt="Detail panel with 60-second charts and the heaviest apps">
</picture>

*Images are rendered from sample data.*

## What it does

- Shows each value with a line for the last 60 seconds, next to the clock.
- Turns orange at 80%. If CPU or RAM stays at 92% or more for 30 seconds, the background fills and you get one notification.
- Click the strip to see the heaviest apps, sorted by the value you clicked.
- Names things clearly: `svchost.exe` appears as the service running inside it, common Windows processes get a short explanation, and embedded web views count towards the app that opened them.
- Follows the Windows light or dark theme.

## Install

It needs 64-bit Windows 11. There is nothing else to install, and it does not need administrator rights.

1. Download the zip from the [latest release](https://github.com/burbahgit/LoadBar/releases/latest) and extract it to a permanent folder, such as `C:\Tools\LoadBar`.
2. Double-click `LoadBar.exe`. The program is not signed, so Windows may warn you the first time: choose **More info > Run anyway**.
3. Right-click the strip and choose **Start with Windows**.

To update, choose **Exit LoadBar**, extract the new files over the old ones and start it again. Your settings are kept.

**Build it yourself:** download the code (**Code > Download ZIP**), extract it and double-click `build.bat`. It uses the C# compiler that comes with .NET Framework 4, creates `LoadBar.exe` and starts it.

To remove it, turn off **Start with Windows**, choose **Exit LoadBar**, then delete the folder and `%AppData%\LoadBar`.

## Use

| Action | Result |
|---|---|
| Click the strip | Open the detail panel |
| Click a load warning | Open the panel, sorted by CPU or RAM |
| Drag the strip | Move it; the position is remembered |
| Right-click the strip | Settings |
| Hover over an app | Explanation, publisher, location and what started it |
| Click an app | Open its folder, search the web or copy the details |

## Troubleshooting

- **The strip does not appear:** right-click the LoadBar icon among the hidden icons near the clock and choose **Show as floating strip**.
- **It covers your taskbar icons:** drag it. **Reset position** puts it back.
- **Windows blocks it:** the program is not signed, so Smart App Control or a company policy may stop it.
- **GPU shows "–":** the graphics driver gives no reading. Turn off **Show GPU**.

## Limits

- Windows 11 has no supported way to add items to the taskbar. LoadBar places its window there itself, so a Windows update can break it. The floating strip is the fallback.
- Main display's taskbar only.
- No temperatures, disk or network.
- Percentages are based on busy time and can differ from Task Manager by a few points.
- Service names appear in your Windows display language.
- The publisher is what the file says about itself. LoadBar does not check signatures and is not a security tool.

## Privacy

LoadBar sends nothing by itself. **Search the web** opens your browser with a Google search for the file or service name.

## License

[MIT](LICENSE)

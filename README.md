# Profile Manager for Claude

Keep personal, work, and client Claude accounts on the same computer. Each desktop profile has its own sign-in and settings. Profile Manager also finds your local Claude Code sessions, backs them up, and helps you move them to a new PC.

[Website and screenshots](https://philip-droubi.github.io/claude-profile-manager/) · [Latest release](https://github.com/Philip-Droubi/claude-profile-manager/releases/latest)

## Download v1.0

| Platform | Download | What you get |
| --- | --- | --- |
| Windows 10 or 11, x64 | [Windows ZIP](https://github.com/Philip-Droubi/claude-profile-manager/releases/download/v1.0/ClaudeProfileManager-v1.0-windows.zip) | The portable app plus the guides in 18 languages, license, and notices in `Docs/`. |
| Windows 10 or 11, x64 | [Standalone EXE](https://github.com/Philip-Droubi/claude-profile-manager/releases/download/v1.0/ClaudeProfileManager.exe) | The same app in one file. Run it directly or choose **About → Install on this PC** for a per-user installation with shortcuts. |
| macOS 15 or later · **Preview** | [Mac ZIP](https://github.com/Philip-Droubi/claude-profile-manager/releases/download/v1.0/ClaudeProfileManager-v1.0-mac.zip) | Apple Silicon and Intel apps in one archive. Choose the app for your chip and drag it into Applications. |

[Download the English user guide](https://github.com/Philip-Droubi/claude-profile-manager/releases/download/v1.0/README.txt) · [SHA-256 checksums](https://github.com/Philip-Droubi/claude-profile-manager/releases/download/v1.0/SHA256SUMS.txt)

![Profiles screen showing separate Main, Work, and Client accounts with demo data](https://raw.githubusercontent.com/Philip-Droubi/claude-profile-manager/main/docs/images/profiles.png)

## Start on Windows

1. Install Claude Desktop and open it once, then close it.
2. Extract the Windows ZIP and run `ClaudeProfileManager.exe`, or run the standalone EXE.
3. Open **Profiles**, add a profile, and launch it. Sign in with the Claude account you want to use there.
4. Open **Backup & move** to make your first backup. Keep the password somewhere safe if you choose encryption.

## What you can do

- **Switch accounts.** Launch a profile from the app or its Windows shortcut.
- **Find a local session.** Search Claude Code sessions across profiles, resume one, or export it as Markdown. Claude’s online Chat conversations use Claude’s own export.
- **Move to a new PC.** Pack profiles and sessions into a `.cpm` file, copy it across, and unpack it. Sign in again and point the app to your project folders.
- **Free disk space.** Review caches, logs, and old versions, then select the items you want to clean.

The Mac build is a preview. Windows shortcuts are specific to Windows, and the Mac backup flow still needs testing on physical hardware.

## Help and license

Open **Help & About** for the guide in your language. The ZIP downloads also include it in `Docs/`. [Report an issue](https://github.com/Philip-Droubi/claude-profile-manager/issues). Please leave account details and chat contents out of issue reports.

Made by Philip Droubi. Distributed under [GNU GPL v3](https://github.com/Philip-Droubi/claude-profile-manager/blob/main/LICENSE) with [additional terms and third-party notices](https://github.com/Philip-Droubi/claude-profile-manager/blob/main/NOTICE). Profile Manager for Claude is an independent project and is not affiliated with Anthropic.

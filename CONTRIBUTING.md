# Contributing to Profile Manager for Claude

## Report a bug or suggest a feature

[Open an issue](https://github.com/Philip-Droubi/claude-profile-manager/issues). For a bug, include the app version from **Help & About**, your operating system, the app language, and the steps that reproduce it. Describe what you expected and what happened. For a feature request, describe the task you want to do.

Use demo data in screenshots. Leave out chat transcripts, account details, backup passwords, and private project paths.

## Improve a translation

The [language files](src/Cpm.App/Languages/) contain the interface text. The [translated guides](src/Cpm.App/ReadMe/) contain the help shown in the app. For a wording correction, edit the affected language. When adding an interface string, include it in all 18 languages and preserve any placeholders. Check changed screens in a right-to-left language such as Arabic.

## Change the code

1. Install the .NET SDK version listed in [global.json](global.json). The [developer guide](docs/DEVELOPING.md) explains the C# and Avalonia project layout and the build options.
2. Test profile, session, and backup changes with disposable data. Launch the app with `--sandbox <directory>` to use a separate data folder.
3. Run `dotnet test tests/Cpm.Tests -m:1 --filter "Heavy!=1"` from the repository root. To build the distributable on Windows, run `build.cmd -Rebuild` to keep the current version number.
4. [Open a pull request](https://github.com/Philip-Droubi/claude-profile-manager/compare). Describe what changed and how you checked it. Include a screenshot for a visible change when it helps reviewers see the result.

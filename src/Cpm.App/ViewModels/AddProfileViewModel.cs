// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using Cpm.Core.Claude;
using Cpm.Core.Localization;

namespace Cpm.App.ViewModels;

/// <summary>What the add-profile wizard needs from the rest of the app. The app's own is AddProfileBackend;
/// tests and demo mode use stand-ins.</summary>
public interface IAddProfileBackend : ISignInBackend
{
    IReadOnlyList<(string Id, string Name)> Profiles { get; }
    IReadOnlyList<string> LeftOut { get; }

    /// <summary>Set when the shortcuts will point at this copy of the app because it is not installed.</summary>
    string? ShortcutNote { get; }

    /// <summary>Makes the profile and returns its id.</summary>
    Task<string> CreateAsync(CreateOptions o);
}

/// <summary>A colour swatch in the wizard.</summary>
public sealed partial class ColorChoiceViewModel : ObservableObject
{
    public ColorChoiceViewModel(string hex, int index, Action<ColorChoiceViewModel> select)
    {
        Hex = hex;
        Name = L.F("Colour {0}", index + 1);
        SelectCommand = new RelayCommand(() => select(this));
    }

    public string Hex { get; }
    public string Name { get; }
    public IRelayCommand SelectCommand { get; }
    [ObservableProperty] public partial bool IsSelected { get; set; }
}

/// <summary>A profile to copy Claude Code settings from (Id null = don't copy).</summary>
public sealed record CopyChoice(string? Id, string Name);

/// <summary>Another profile whose Claude is open while the new one signs in.</summary>
public sealed class RunningProfileViewModel
{
    private readonly Func<Task> _close;

    public RunningProfileViewModel(string id, string name, Func<Task> close)
    {
        Id = id;
        Name = name;
        _close = close;
        CloseCommand = new AsyncRelayCommand(Close);
        CloseName = L.F("Close Claude ({0})", name);
    }

    public string Id { get; }
    public string Name { get; }
    public string CloseName { get; }
    public IAsyncRelayCommand CloseCommand { get; }
    public Task Close() => _close();
}

/// <summary>
/// The add-profile wizard (SPEC P3, L3): 1 name and colour → 2 options → 3 creating → 4 sign in. The sign-in step
/// lists the other open profiles, because Claude sends a browser sign-in to the window that is open.
/// </summary>
public sealed partial class AddProfileViewModel : ObservableObject
{
    private readonly IAddProfileBackend _b;

    public AddProfileViewModel(IAddProfileBackend backend)
    {
        _b = backend;
        for (var i = 0; i < ProfileColors.Palette.Count; i++)
            Colors.Add(new ColorChoiceViewModel(ProfileColors.Palette[i], i, SelectColor));
        CopyChoices.Add(new CopyChoice(null, L.T("Don't copy")));
        foreach (var (id, name) in backend.Profiles) CopyChoices.Add(new CopyChoice(id, name));
        SelectedCopyFrom = CopyChoices[0];
        NextCommand = new RelayCommand(Next, CanNext);
        BackCommand = new RelayCommand(() => Step = Math.Max(0, Step - 1), () => Step == 1);
        SelectColor(Colors[Math.Min(1, Colors.Count - 1)]);
        Name = "";
    }

    public ObservableCollection<ColorChoiceViewModel> Colors { get; } = new();
    public ObservableCollection<CopyChoice> CopyChoices { get; } = new();

    public IRelayCommand NextCommand { get; }
    public IRelayCommand BackCommand { get; }

    /// <summary>Raised when the wizard should close (Done, or Cancel).</summary>
    public event EventHandler? CloseRequested;

    [ObservableProperty]
    [NotifyPropertyChangedFor(nameof(IsStep0), nameof(IsStep1), nameof(IsStep2), nameof(IsStep3), nameof(StepTitle), nameof(NextText), nameof(ShowNext), nameof(ShowCancel))]
    public partial int Step { get; private set; }

    [ObservableProperty] public partial string Name { get; set; }
    [ObservableProperty] public partial string? NameError { get; private set; }
    [ObservableProperty] public partial string SlugHint { get; private set; } = "";
    [ObservableProperty] public partial string Color { get; private set; } = ProfileColors.Palette[1];
    [ObservableProperty] public partial bool DesktopShortcut { get; set; } = true;
    [ObservableProperty] public partial bool StartMenuShortcut { get; set; } = true;
    [ObservableProperty] public partial CopyChoice? SelectedCopyFrom { get; set; }
    [ObservableProperty] public partial string? CreateError { get; private set; }
    [ObservableProperty] public partial string LeftOutText { get; private set; } = "";
    [ObservableProperty] public partial string? NewId { get; private set; }

    /// <summary>The sign-in step, once the profile is made (shared with the restore wizard).</summary>
    [ObservableProperty] public partial SignInStepViewModel? SignIn { get; private set; }

    public bool IsStep0 => Step == 0;
    public bool IsStep1 => Step == 1;
    public bool IsStep2 => Step == 2;
    public bool IsStep3 => Step == 3;
    public bool HasLeftOut => LeftOutText.Length > 0;
    public string? ShortcutNote => _b.ShortcutNote;
    public bool HasShortcutNote => _b.ShortcutNote != null;
    public bool ShowNext => Step != 2;

    /// <summary>Once the profile is being made, there is nothing to cancel: the last step only has Done.</summary>
    public bool ShowCancel => Step < 2;

    public string StepTitle => Step switch
    {
        0 => L.T("Step 1 of 4: Name and colour"),
        1 => L.T("Step 2 of 4: Options"),
        2 => L.T("Step 3 of 4: Creating the profile"),
        _ => L.T("Step 4 of 4: Sign in"),
    };

    public string NextText => Step switch { 1 => L.T("Create"), 3 => L.T("Done"), _ => L.T("Next") };

    partial void OnNameChanged(string value)
    {
        var slug = SlugRules.ToSlug(value ?? "");
        NameError = value is null or "" ? null : SlugRules.ValidateName(value) ?? (Exists(value, slug) ? L.T("A profile with this name already exists.") : null);
        SlugHint = slug.Length > 0 && NameError == null ? L.F("Folder name: {0}", slug) : "";
        NextCommand?.NotifyCanExecuteChanged();
    }

    partial void OnStepChanged(int value)
    {
        NextCommand.NotifyCanExecuteChanged();
        BackCommand.NotifyCanExecuteChanged();
    }

    private bool Exists(string name, string slug) =>
        _b.Profiles.Any(p => string.Equals(p.Id, slug, StringComparison.OrdinalIgnoreCase) || string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase));

    private bool CanNext() => Step switch
    {
        0 => !string.IsNullOrWhiteSpace(Name) && NameError == null,
        1 => true,
        3 => true,
        _ => false,
    };

    private void Next()
    {
        switch (Step)
        {
            case 0: Step = 1; break;
            case 1: _ = CreateAsync(); break;
            case 3: Finish(); break;
        }
    }

    private void SelectColor(ColorChoiceViewModel choice)
    {
        foreach (var c in Colors) c.IsSelected = ReferenceEquals(c, choice);
        Color = choice.Hex;
    }

    /// <summary>Step 3: makes the profile, then moves to the sign-in step with the other open profiles listed.</summary>
    public async Task CreateAsync()
    {
        Step = 2;
        CreateError = null;
        try
        {
            NewId = await _b.CreateAsync(new CreateOptions(Name.Trim(), Color, DesktopShortcut, StartMenuShortcut, SelectedCopyFrom?.Id));
        }
        catch (Exception e) when (e is ProfileExistsException or VirtualizedTwinException or InsideClaudeViewException
                                      or ArgumentException or IOException or UnauthorizedAccessException)
        {
            CreateError = e.Message;
            Step = 1;
            return;
        }
        LeftOutText = _b.LeftOut.Count == 0 ? "" : L.F("Left out of the copied settings, because they hold sign-in secrets: {0}", string.Join(", ", _b.LeftOut));
        OnPropertyChanged(nameof(HasLeftOut));
        SignIn = new SignInStepViewModel(_b, NewId!, Name.Trim());
        await SignIn.LoadRunningOthersAsync();
        Step = 3;
    }

    /// <summary>Snapshot tests: the "creating" step without starting anything.</summary>
    public void ShowCreatingForSnapshot() => Step = 2;

    public void Cancel()
    {
        SignIn?.Stop();
        CloseRequested?.Invoke(this, EventArgs.Empty);
    }

    private void Finish()
    {
        SignIn?.Stop();
        CloseRequested?.Invoke(this, EventArgs.Empty);
    }
}

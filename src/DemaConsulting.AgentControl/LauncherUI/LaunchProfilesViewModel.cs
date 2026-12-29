// Copyright (c) DEMA Consulting
// 
// Permission is hereby granted, free of charge, to any person obtaining a copy
// of this software and associated documentation files (the "Software"), to deal
// in the Software without restriction, including without limitation the rights
// to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
// copies of the Software, and to permit persons to whom the Software is
// furnished to do so, subject to the following conditions:
// 
// The above copyright notice and this permission notice shall be included in all
// copies or substantial portions of the Software.
// 
// THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
// IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
// FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
// AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
// LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
// OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
// SOFTWARE.

using System.Collections.ObjectModel;
using DemaConsulting.AgentControl.Settings;

namespace DemaConsulting.AgentControl.LauncherUI;

/// <summary>
///     One launch profile as the launch profile editor edits it.
/// </summary>
/// <remarks>
///     A working copy: nothing changes in the settings until the editor's OK and the Settings window's
///     Save. Raises <see cref="Edited"/> after every change so the editor can check every profile's name
///     again. Not thread-safe; used on the UI thread.
/// </remarks>
internal sealed class LaunchProfileItemViewModel : ViewModelBase
{
    /// <summary>
    ///     Backing field for <see cref="Name"/>.
    /// </summary>
    private string? _name;

    /// <summary>
    ///     Backing field for <see cref="AgentTool"/>.
    /// </summary>
    private AgentToolKind _agentTool;

    /// <summary>
    ///     Backing field for <see cref="CustomCommand"/>.
    /// </summary>
    private string? _customCommand;

    /// <summary>
    ///     Backing field for <see cref="Arguments"/>.
    /// </summary>
    private string? _arguments;

    /// <summary>
    ///     Initializes a new instance of the <see cref="LaunchProfileItemViewModel"/> class.
    /// </summary>
    /// <param name="id">The profile's id, kept unchanged so defaults that refer to it still do.</param>
    /// <param name="name">The profile's name.</param>
    /// <param name="agentTool">The profile's tool.</param>
    /// <param name="customCommand">The profile's custom command.</param>
    /// <param name="arguments">The profile's arguments.</param>
    /// <param name="referenceCount">How many repos and groups chose the profile when the Settings window
    ///     opened, plus one when it is the Settings default chosen when the editor opened.</param>
    public LaunchProfileItemViewModel(
        string id, string? name, AgentToolKind agentTool, string? customCommand, string? arguments, int referenceCount)
    {
        Id = id;
        _name = name;
        _agentTool = agentTool;
        _customCommand = customCommand;
        _arguments = arguments;
        ReferenceCount = referenceCount;
    }

    /// <summary>
    ///     Raised after any of the profile's values changed.
    /// </summary>
    public event EventHandler? Edited;

    /// <summary>
    ///     Gets the profile's id.
    /// </summary>
    public string Id { get; }

    /// <summary>
    ///     Gets how many repos, groups and the Settings default chose the profile (for the removal warning).
    /// </summary>
    public int ReferenceCount { get; }

    /// <summary>
    ///     Gets or sets the profile's name.
    /// </summary>
    public string? Name
    {
        get => _name;
        set
        {
            if (SetField(ref _name, value))
            {
                OnPropertyChanged(nameof(DisplayName));
                Edited?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    /// <summary>
    ///     Gets the text the list shows for the profile: its name, or a placeholder while it has none.
    /// </summary>
    public string DisplayName => LaunchProfileRules.NormalizeName(_name) ?? "(no name)";

    /// <summary>
    ///     Gets or sets the agent tool the profile launches.
    /// </summary>
    public AgentToolKind AgentTool
    {
        get => _agentTool;
        set
        {
            if (SetField(ref _agentTool, value))
            {
                OnPropertyChanged(nameof(IsCustomTool));
                OnPropertyChanged(nameof(ArgumentsHelp));
                OnPropertyChanged(nameof(ToolName));
                Edited?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    /// <summary>
    ///     Gets the friendly name of the profile's tool, shown under its name in the list.
    /// </summary>
    public string ToolName => AgentToolCatalog.GetDisplayName(_agentTool);

    /// <summary>
    ///     Gets a value indicating whether the profile runs a custom command, so its command box is shown.
    /// </summary>
    public bool IsCustomTool => _agentTool == AgentToolKind.Custom;

    /// <summary>
    ///     Gets or sets the custom command the profile runs when its tool is <see cref="AgentToolKind.Custom"/>.
    /// </summary>
    public string? CustomCommand
    {
        get => _customCommand;
        set
        {
            if (SetField(ref _customCommand, value))
            {
                Edited?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    /// <summary>
    ///     Gets or sets the arguments added after the tool's command.
    /// </summary>
    public string? Arguments
    {
        get => _arguments;
        set
        {
            // One line: a pasted line break shows at once as a space
            if (SetField(ref _arguments, LaunchProfileRules.ToOneLine(value)))
            {
                Edited?.Invoke(this, EventArgs.Empty);
            }
        }
    }

    /// <summary>
    ///     Gets the tooltip of the arguments box: the profile tool's common flags and an example.
    /// </summary>
    public string ArgumentsHelp => AgentToolCatalog.GetArgumentsHelp(_agentTool);

    /// <summary>
    ///     Creates the profile the editor returns, cleaned up.
    /// </summary>
    /// <returns>The profile: the name and arguments cleaned up, the custom command trimmed and kept only
    ///     for <see cref="AgentToolKind.Custom"/>.</returns>
    public LaunchProfile ToProfile() => new()
    {
        Id = Id,
        Name = LaunchProfileRules.NormalizeName(_name),
        AgentTool = _agentTool,
        CustomCommand = _agentTool == AgentToolKind.Custom ? _customCommand?.Trim() : null,
        Arguments = LaunchProfileRules.NormalizeArguments(_arguments)
    };
}

/// <summary>
///     View model of the launch profile editor: adds, edits, reorders and removes the user's launch
///     profiles on a working copy and returns the edited list on OK.
/// </summary>
/// <remarks>
///     <para>
///     Opened from the Settings window, which keeps the result in its own working copy until Save, so the
///     editor itself never touches the settings and does no I/O. Every profile must have a usable name (see
///     <see cref="LaunchProfileRules.ValidateName"/>) and a custom-command profile a command; OK is
///     unavailable until they do, with the first problem shown. Removing a profile that repos, groups or
///     the Settings default chose asks first (<see cref="RemoveRequested"/>); once the settings are saved
///     the repos and groups inherit and the Settings default becomes the first profile.
///     </para>
///     <para>
///     Launch profiles are the only way to choose what a launch runs, so there is always at least one: the
///     last profile cannot be removed (see <see cref="RemoveToolTip"/>), and an editor given none starts
///     with the GitHub Copilot CLI profile (see <see cref="LaunchProfileRules.CreateToolProfile"/>).
///     </para>
///     <para>
///     Not thread-safe; used on the UI thread.
///     </para>
/// </remarks>
internal sealed class LaunchProfilesViewModel : ViewModelBase
{
    /// <summary>
    ///     Creates the id of a new profile; injected so tests are deterministic.
    /// </summary>
    private readonly Func<string> _createId;

    /// <summary>
    ///     Backing field for <see cref="SelectedProfile"/>.
    /// </summary>
    private LaunchProfileItemViewModel? _selectedProfile;

    /// <summary>
    ///     Backing field for <see cref="ErrorText"/>.
    /// </summary>
    private string? _errorText;

    /// <summary>
    ///     Whether the editor has answered (OK or Cancel), so it answers only once.
    /// </summary>
    private bool _completed;

    /// <summary>
    ///     Initializes a new instance of the <see cref="LaunchProfilesViewModel"/> class.
    /// </summary>
    /// <param name="profiles">The profiles to edit, in order; copied, never changed.</param>
    /// <param name="referenceCount">Tells how many repos, groups and the Settings default chose a profile,
    ///     by id; <see langword="null"/> for none.</param>
    /// <param name="createId">Creates the id of a new profile; <see langword="null"/> for
    ///     <see cref="LaunchProfileRules.CreateId"/>.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="profiles"/> is
    ///     <see langword="null"/>.</exception>
    public LaunchProfilesViewModel(
        IEnumerable<LaunchProfile> profiles, Func<string, int>? referenceCount = null, Func<string>? createId = null)
    {
        ArgumentNullException.ThrowIfNull(profiles);

        _createId = createId ?? LaunchProfileRules.CreateId;
        Profiles = [];
        AddCommand = new RelayCommand(Add);
        RemoveCommand = new RelayCommand(RequestRemove, () => _selectedProfile is not null && Profiles.Count > 1);
        MoveUpCommand = new RelayCommand(() => Move(-1), () => CanMove(-1));
        MoveDownCommand = new RelayCommand(() => Move(1), () => CanMove(1));
        AcceptCommand = new RelayCommand(Accept, () => _errorText is null);
        CancelCommand = new RelayCommand(Cancel);
        foreach (var profile in profiles.Where(profile => profile?.AgentTool is not null && profile.Id is not null))
        {
            AddItem(new LaunchProfileItemViewModel(
                profile.Id!, profile.Name, profile.AgentTool!.Value, profile.CustomCommand, profile.Arguments,
                referenceCount?.Invoke(profile.Id!) ?? 0));
        }

        // There is always at least one profile to launch with
        if (Profiles.Count == 0)
        {
            var profile = LaunchProfileRules.CreateToolProfile(AgentToolKind.CopilotCli, null, null, _createId());
            AddItem(new LaunchProfileItemViewModel(profile.Id!, profile.Name, AgentToolKind.CopilotCli, null, null, 0));
        }

        SelectedProfile = Profiles.FirstOrDefault();
        Validate();
    }

    /// <summary>
    ///     Raised on OK, before <see cref="Completed"/>, with the edited profiles in order.
    /// </summary>
    public event EventHandler<IReadOnlyList<LaunchProfile>>? Accepted;

    /// <summary>
    ///     Raised once, when the editor is answered (OK or Cancel), so the view closes.
    /// </summary>
    public event EventHandler? Completed;

    /// <summary>
    ///     Raised when the user asks to remove a profile that repos, groups or the Settings default chose;
    ///     the view confirms (see <see cref="GetRemovalWarning"/>) and calls <see cref="Remove"/> only if
    ///     the user agrees.
    /// </summary>
    public event EventHandler<LaunchProfileItemViewModel>? RemoveRequested;

    /// <summary>
    ///     The tooltip of the Remove button while it removes the selected profile.
    /// </summary>
    public const string RemoveToolTipText =
        "Remove the selected launch profile; repos and groups that chose it use the profile they inherit";

    /// <summary>
    ///     The tooltip of the Remove button while only one profile is left, saying why it cannot be removed.
    /// </summary>
    public const string LastProfileToolTipText =
        "The last launch profile cannot be removed: AgentControl launches every repo with a launch profile. " +
        "Add another profile first, or change this one.";

    /// <summary>
    ///     Gets the agent tool choices of a profile, in the order defined by architecture.md's
    ///     "Configurable agent tool and shell" decision.
    /// </summary>
    public static IReadOnlyList<AgentToolKind> AvailableAgentTools { get; } =
    [
        AgentToolKind.CopilotCli,
        AgentToolKind.Cursor,
        AgentToolKind.ClaudeCode,
        AgentToolKind.Custom
    ];

    /// <summary>
    ///     Gets the profiles, in the order they are saved and listed.
    /// </summary>
    public ObservableCollection<LaunchProfileItemViewModel> Profiles { get; }

    /// <summary>
    ///     Gets the tooltip of the Remove button: what it does, or, while only one profile is left, why it
    ///     cannot remove it.
    /// </summary>
    public string RemoveToolTip => Profiles.Count > 1 ? RemoveToolTipText : LastProfileToolTipText;

    /// <summary>
    ///     Gets or sets the profile selected in the list, the one the fields edit and the buttons act on.
    /// </summary>
    public LaunchProfileItemViewModel? SelectedProfile
    {
        get => _selectedProfile;
        set
        {
            if (SetField(ref _selectedProfile, value))
            {
                OnPropertyChanged(nameof(HasSelection));
                RaiseCommandStates();
            }
        }
    }

    /// <summary>
    ///     Gets a value indicating whether a profile is selected, so the fields are enabled.
    /// </summary>
    public bool HasSelection => _selectedProfile is not null;

    /// <summary>
    ///     Gets the first problem that keeps OK unavailable, or <see langword="null"/> when there is none.
    /// </summary>
    public string? ErrorText
    {
        get => _errorText;
        private set
        {
            if (SetField(ref _errorText, value))
            {
                OnPropertyChanged(nameof(HasError));
                AcceptCommand.RaiseCanExecuteChanged();
            }
        }
    }

    /// <summary>
    ///     Gets a value indicating whether <see cref="ErrorText"/> has text to show.
    /// </summary>
    public bool HasError => _errorText is not null;

    /// <summary>
    ///     Gets the command of the Add button: adds a new profile (named "New profile", "New profile (2)"...,
    ///     launching GitHub Copilot CLI) at the end and selects it.
    /// </summary>
    public RelayCommand AddCommand { get; }

    /// <summary>
    ///     Gets the command of the Remove button: removes the selected profile, asking first when it is
    ///     chosen somewhere; unavailable while only one profile is left.
    /// </summary>
    public RelayCommand RemoveCommand { get; }

    /// <summary>
    ///     Gets the command of the Move up button.
    /// </summary>
    public RelayCommand MoveUpCommand { get; }

    /// <summary>
    ///     Gets the command of the Move down button.
    /// </summary>
    public RelayCommand MoveDownCommand { get; }

    /// <summary>
    ///     Gets the command of the OK button; unavailable while a profile has a problem.
    /// </summary>
    public RelayCommand AcceptCommand { get; }

    /// <summary>
    ///     Gets the command of the Cancel button: closes without changing anything.
    /// </summary>
    public RelayCommand CancelCommand { get; }

    /// <summary>
    ///     Describes what removing a profile causes, for the confirmation the user sees.
    /// </summary>
    /// <param name="profile">The profile about to be removed.</param>
    /// <returns>A question naming the profile and how many places chose it.</returns>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="profile"/> is
    ///     <see langword="null"/>.</exception>
    public static string GetRemovalWarning(LaunchProfileItemViewModel profile)
    {
        ArgumentNullException.ThrowIfNull(profile);

        var places = profile.ReferenceCount == 1 ? "1 repo, group or default uses" : $"{profile.ReferenceCount} repos, groups or defaults use";
        return $"Remove the launch profile '{profile.DisplayName}'?\n\n" +
               $"{places} it. Once the settings are saved they use the launch profile they inherit instead.";
    }

    /// <summary>
    ///     Removes a profile from the working list and selects its neighbor; the last profile is never
    ///     removed.
    /// </summary>
    /// <param name="profile">The profile to remove.</param>
    /// <exception cref="ArgumentNullException">Thrown when <paramref name="profile"/> is
    ///     <see langword="null"/>.</exception>
    public void Remove(LaunchProfileItemViewModel profile)
    {
        ArgumentNullException.ThrowIfNull(profile);

        var index = Profiles.IndexOf(profile);
        if (index < 0 || Profiles.Count <= 1)
        {
            return;
        }

        profile.Edited -= OnItemEdited;
        Profiles.RemoveAt(index);
        OnProfileCountChanged();
        SelectedProfile = Profiles[Math.Min(index, Profiles.Count - 1)];
        Validate();
    }

    /// <summary>
    ///     Answers the editor with Cancel: nothing changes. Does nothing once the editor has answered.
    /// </summary>
    public void Cancel()
    {
        if (_completed)
        {
            return;
        }

        _completed = true;
        Completed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    ///     Answers the editor with OK when every profile can be saved.
    /// </summary>
    private void Accept()
    {
        if (_completed || _errorText is not null)
        {
            return;
        }

        _completed = true;
        Accepted?.Invoke(this, [.. Profiles.Select(item => item.ToProfile())]);
        Completed?.Invoke(this, EventArgs.Empty);
    }

    /// <summary>
    ///     Adds a new profile with a free name at the end and selects it.
    /// </summary>
    private void Add()
    {
        var names = Profiles.Select(item => item.Name).ToList();
        var name = "New profile";
        var number = 2;
        while (LaunchProfileRules.ValidateName(name, names) != LaunchProfileNameProblem.None)
        {
            name = $"New profile ({number++})";
        }

        SelectedProfile = AddItem(new LaunchProfileItemViewModel(_createId(), name, AgentToolKind.CopilotCli, null, null, 0));
        Validate();
    }

    /// <summary>
    ///     Removes the selected profile, or asks first when it is chosen somewhere.
    /// </summary>
    private void RequestRemove()
    {
        if (_selectedProfile is not { } profile)
        {
            return;
        }

        if (profile.ReferenceCount > 0)
        {
            RemoveRequested?.Invoke(this, profile);
        }
        else
        {
            Remove(profile);
        }
    }

    /// <summary>
    ///     Tells whether the selected profile can move by an offset.
    /// </summary>
    /// <param name="offset">-1 for up, 1 for down.</param>
    /// <returns><see langword="true"/> when a profile is selected and the move stays in the list.</returns>
    private bool CanMove(int offset)
    {
        var index = _selectedProfile is null ? -1 : Profiles.IndexOf(_selectedProfile);
        return index >= 0 && index + offset >= 0 && index + offset < Profiles.Count;
    }

    /// <summary>
    ///     Moves the selected profile by an offset, keeping it selected.
    /// </summary>
    /// <param name="offset">-1 for up, 1 for down.</param>
    private void Move(int offset)
    {
        if (!CanMove(offset))
        {
            return;
        }

        var profile = _selectedProfile!;
        var index = Profiles.IndexOf(profile);
        Profiles.Move(index, index + offset);
        SelectedProfile = profile;
        RaiseCommandStates();
    }

    /// <summary>
    ///     Adds a profile to the list and watches its edits.
    /// </summary>
    /// <param name="item">The profile.</param>
    /// <returns>The same profile.</returns>
    private LaunchProfileItemViewModel AddItem(LaunchProfileItemViewModel item)
    {
        item.Edited += OnItemEdited;
        Profiles.Add(item);
        OnProfileCountChanged();
        return item;
    }

    /// <summary>
    ///     Refreshes what depends on how many profiles there are: the Remove button and its tooltip.
    /// </summary>
    private void OnProfileCountChanged()
    {
        OnPropertyChanged(nameof(RemoveToolTip));
        RemoveCommand.RaiseCanExecuteChanged();
    }

    /// <summary>
    ///     Checks every profile again after one was edited.
    /// </summary>
    /// <param name="sender">The edited profile.</param>
    /// <param name="e">Event arguments (unused).</param>
    private void OnItemEdited(object? sender, EventArgs e) => Validate();

    /// <summary>
    ///     Finds the first problem of any profile (in list order) and shows it.
    /// </summary>
    private void Validate()
    {
        string? problem = null;
        foreach (var item in Profiles)
        {
            var others = Profiles.Where(other => !ReferenceEquals(other, item)).Select(other => other.Name);
            problem = LaunchProfileRules.ValidateName(item.Name, others) switch
            {
                LaunchProfileNameProblem.Empty => "Every launch profile needs a name.",
                LaunchProfileNameProblem.TooLong =>
                    $"The name '{item.DisplayName}' is longer than {LaunchProfileRules.MaxNameLength} characters.",
                LaunchProfileNameProblem.Duplicate => $"Two launch profiles are named '{item.DisplayName}'.",
                _ => item.IsCustomTool && string.IsNullOrWhiteSpace(item.CustomCommand)
                    ? $"The launch profile '{item.DisplayName}' runs a custom command: enter the command."
                    : null
            };
            if (problem is not null)
            {
                break;
            }
        }

        ErrorText = problem;
    }

    /// <summary>
    ///     Refreshes the enabled state of the commands that depend on the selection.
    /// </summary>
    private void RaiseCommandStates()
    {
        RemoveCommand.RaiseCanExecuteChanged();
        MoveUpCommand.RaiseCanExecuteChanged();
        MoveDownCommand.RaiseCanExecuteChanged();
    }
}

// Copyright (C) 2026 Remote Buddy Contributors
// SPDX-License-Identifier: GPL-3.0-only

using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RemoteBuddy.App.Services;
using RemoteBuddy.Core.Diagnostics;
using RemoteBuddy.Core.Models;

namespace RemoteBuddy.App.ViewModels;

public sealed record MappingApplicationScope(string Label, ApplicationButtonProfile? Profile);

public partial class MappingViewModel
{
    public ObservableCollection<MappingApplicationScope> ApplicationScopes { get; } = new();

    [ObservableProperty]
    private ObservableCollection<InstalledApplication> _availableApplications = new();

    private bool _applicationsLoaded;

    /// <summary>
    /// Lazily populates the application dropdown. Called when the mapping page
    /// is first shown, never from the ViewModel constructor, because enumeration
    /// scans packages, manifests, registry and running processes synchronously.
    /// </summary>
    public void EnsureApplicationsLoaded()
    {
        if (_applicationsLoaded) return;
        _applicationsLoaded = true;
        RefreshAvailableApplications();
    }

    [ObservableProperty]
    private MappingApplicationScope? _selectedApplicationScope;

    [ObservableProperty]
    private InstalledApplication? _selectedInstalledApplication;

    [ObservableProperty]
    private InstalledApplication? _selectedCustomApplicationCandidate;

    public void RefreshAvailableApplications(bool forceRefresh = false)
    {
        string? previous = SelectedInstalledApplication?.ExecutablePath;
        string? previousCustom = SelectedCustomApplicationCandidate?.ExecutablePath;

        // Build the full list first, then replace the collection in one shot so
        // hundreds of entries do not raise hundreds of CollectionChanged events.
        var items = new List<InstalledApplication>
        {
            new("选择已安装应用…", string.Empty, string.Empty)
        };
        items.AddRange(InstalledApplicationCatalog.GetInstalledApplications(forceRefresh));
        AvailableApplications = new ObservableCollection<InstalledApplication>(items);

        SelectedInstalledApplication = AvailableApplications.FirstOrDefault(app =>
            !string.IsNullOrEmpty(previous) && string.Equals(app.ExecutablePath, previous, StringComparison.OrdinalIgnoreCase))
            ?? AvailableApplications[0];
        SelectedCustomApplicationCandidate = AvailableApplications.FirstOrDefault(app =>
            !string.IsNullOrEmpty(previousCustom) && string.Equals(app.ExecutablePath, previousCustom, StringComparison.OrdinalIgnoreCase))
            ?? AvailableApplications[0];
    }

    [RelayCommand]
    public void AddSelectedApplication()
    {
        if (SelectedInstalledApplication is { ExecutablePath: { Length: > 0 } path } app)
            AddApplicationMapping(path, app.PackageFamilyName);
    }

    [RelayCommand]
    public void AddSelectedCustomApplication()
    {
        if (SelectedCustomApplicationCandidate is { ExecutablePath: { Length: > 0 } path })
            AddCustomApplication(path);
    }

    [RelayCommand]
    public void RefreshApplications() => RefreshAvailableApplications(forceRefresh: true);

    private bool _refreshingApplicationScopes;
    private ApplicationButtonProfile? ActiveApplicationProfile => SelectedApplicationScope?.Profile;
    public bool IsApplicationMapping => ActiveApplicationProfile != null;

    internal bool DiffersFromDefaultMapping(RemoteButton button, ButtonTrigger trigger)
    {
        if (SelectedDevice is not { } device || ActiveApplicationProfile is not { } profile ||
            IsNativeKeyboardPassthrough(button)) return false;

        var inherited = device.Mappings?.FirstOrDefault(mapping => mapping.Button == button)
            ?? new ButtonMapping { Button = button };
        var resolved = profile.Resolve(inherited);
        var action = resolved.GetEffectiveAction(trigger);
        var baseAction = inherited.GetEffectiveAction(trigger);
        return !action.Equals(baseAction) ||
            (action.Action == ButtonAction.RepeatSingleClick &&
             !resolved.GetEffectiveAction(ButtonTrigger.SingleClick).Equals(inherited.GetEffectiveAction(ButtonTrigger.SingleClick)));
    }
    public string RestoreEditingActionLabel => IsApplicationMapping ? "继承通用动作" : "恢复此项默认";
    public string? ApplicationMappingPath => ActiveApplicationProfile?.ExecutablePath;

    public string? ApplicationMappingIdentity => ActiveApplicationProfile is not { } profile
        ? null
        : string.IsNullOrEmpty(profile.PackageFamilyName)
            ? profile.ExecutablePath
            : $"{profile.ExecutablePath}\nPackageFamilyName: {profile.PackageFamilyName}";
    public bool CanApplyBrowserMapping => SelectedDevice?.ModelType == RemoteModelType.GoogleG9N9N &&
        (string.Equals(Path.GetFileName(ApplicationMappingPath), "chrome.exe", StringComparison.OrdinalIgnoreCase) ||
         string.Equals(Path.GetFileName(ApplicationMappingPath), "msedge.exe", StringComparison.OrdinalIgnoreCase));

    partial void OnSelectedApplicationScopeChanged(MappingApplicationScope? value)
    {
        if (!_refreshingApplicationScopes)
        {
            CloseEditor();
            NotifyApplicationScopeChanged();
            LoadMappings();
        }
    }

    private void NotifyApplicationScopeChanged()
    {
        OnPropertyChanged(nameof(IsApplicationMapping));
        OnPropertyChanged(nameof(ApplicationMappingPath));
        OnPropertyChanged(nameof(ApplicationMappingIdentity));
        OnPropertyChanged(nameof(CanApplyBrowserMapping));
        OnPropertyChanged(nameof(RestoreEditingActionLabel));
        OnPropertyChanged(nameof(CanRestoreEditingDefault));
    }

    private void RefreshApplicationScopes(ApplicationButtonProfile? selected = null)
    {
        _refreshingApplicationScopes = true;
        try
        {
            ApplicationScopes.Clear();
            ApplicationScopes.Add(new("所有应用（通用）", null));
            foreach (var profile in SelectedDevice?.ApplicationButtonProfiles ?? [])
            {
                string name = Path.GetFileNameWithoutExtension(profile.ExecutablePath);
                ApplicationScopes.Add(new(name, profile));
            }

            SelectedApplicationScope = ApplicationScopes.FirstOrDefault(scope => ReferenceEquals(scope.Profile, selected))
                ?? ApplicationScopes[0];
        }
        finally
        {
            _refreshingApplicationScopes = false;
        }
        NotifyApplicationScopeChanged();
    }

    public void AddApplicationMapping(string executablePath, string? packageFamilyName = null)
    {
        // A packaged app's exe lives under WindowsApps, which a standard user
        // cannot stat; File.Exists would silently reject a perfectly valid
        // selection. Rely on the .exe extension and the catalog/PFN instead.
        if (SelectedDevice is not { } device ||
            !string.Equals(Path.GetExtension(executablePath), ".exe", StringComparison.OrdinalIgnoreCase)) return;

        string path = Path.GetFullPath(executablePath);
        string? familyName = packageFamilyName ?? InstalledApplicationCatalog.TryGetPackageFamilyName(path);
        AppLogger.Info(
            $"Adding app mapping: exe={path}, pfn={familyName ?? "<none>"}, suppliedPfn={packageFamilyName ?? "<none>"}",
            "KeyMapping");

        var profile = device.ApplicationButtonProfiles
            .FirstOrDefault(candidate => candidate.Matches(path, familyName));
        if (profile == null)
        {
            profile = new ApplicationButtonProfile { ExecutablePath = path, PackageFamilyName = familyName };
            var added = profile;
            _config.Update(_ => device.ApplicationButtonProfiles = [.. device.ApplicationButtonProfiles, added]);
        }
        else if (string.IsNullOrEmpty(profile.PackageFamilyName) && !string.IsNullOrEmpty(familyName))
        {
            // Upgrade an existing path-based profile (or one created by manual browse).
            _config.Update(_ => profile.PackageFamilyName = familyName);
        }

        CloseEditor();
        RefreshApplicationScopes(profile);
        LoadMappings();
    }

    public void RemoveApplicationMapping()
    {
        if (SelectedDevice is not { } device || ActiveApplicationProfile is not { } profile) return;
        _config.Update(_ => device.ApplicationButtonProfiles = device.ApplicationButtonProfiles
            .Where(candidate => !ReferenceEquals(candidate, profile)).ToList());
        CloseEditor();
        RefreshApplicationScopes();
        LoadMappings();
    }

    [RelayCommand]
    public void ApplyBrowserMapping()
    {
        if (!CanApplyBrowserMapping || SelectedDevice is not { } device || ActiveApplicationProfile is not { } profile) return;

        _config.Update(_ =>
        {
            Set(RemoteButton.Up, ButtonTrigger.SingleClick, ButtonAction.ScrollUp);
            Set(RemoteButton.Down, ButtonTrigger.SingleClick, ButtonAction.ScrollDown);
            Set(RemoteButton.Left, ButtonTrigger.SingleClick, ButtonAction.DirectPassthrough);
            Set(RemoteButton.Right, ButtonTrigger.SingleClick, ButtonAction.DirectPassthrough);
            Set(RemoteButton.YouTube, ButtonTrigger.SingleClick, ButtonAction.Refresh);
            Set(RemoteButton.Netflix, ButtonTrigger.SingleClick, ButtonAction.CloseWindow);
        });
        CloseEditor();
        LoadMappings();

        void Set(RemoteButton button, ButtonTrigger trigger, ButtonAction action)
        {
            if (profile.OverridesTrigger(button, trigger)) return;
            var inherited = device.ResolveButtonMapping(button, null) ?? new ButtonMapping { Button = button };
            var edited = profile.Resolve(inherited).Clone();
            edited.SetConfiguredAction(trigger, new ConfiguredButtonAction { Action = action });
            profile.SaveButton(inherited, edited);
        }
    }

    private void SaveApplicationMapping(RemoteDevice device, ApplicationButtonProfile profile, ButtonMapping edited)
    {
        if (!_config.Current.Devices.Contains(device) || !device.ApplicationButtonProfiles.Contains(profile)) return;
        var inherited = device.ResolveButtonMapping(edited.Button, null) ?? new ButtonMapping { Button = edited.Button };
        _config.Update(_ => profile.SaveButton(inherited, edited));
        if (!ReferenceEquals(SelectedDevice, device) || !ReferenceEquals(ActiveApplicationProfile, profile)) return;
        MappingRevision++;
        OnPropertyChanged(nameof(MappingRevision));
        OnPropertyChanged(nameof(CanRestoreEditingDefault));
        CanvasStateChanged?.Invoke();
    }
}

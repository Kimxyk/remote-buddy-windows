// Copyright (C) 2026 Remote Buddy Contributors
// SPDX-License-Identifier: GPL-3.0-only

using System.Collections.ObjectModel;
using System.IO;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using RemoteBuddy.Core.Models;

namespace RemoteBuddy.App.ViewModels;

public sealed record MappingApplicationScope(string Label, ApplicationButtonProfile? Profile);

public partial class MappingViewModel
{
    public ObservableCollection<MappingApplicationScope> ApplicationScopes { get; } = new();

    [ObservableProperty]
    private MappingApplicationScope? _selectedApplicationScope;

    private bool _refreshingApplicationScopes;
    private ApplicationButtonProfile? ActiveApplicationProfile => SelectedApplicationScope?.Profile;
    public bool IsApplicationMapping => ActiveApplicationProfile != null;
    public string RestoreEditingActionLabel => IsApplicationMapping ? "继承通用动作" : "恢复此项默认";
    public string? ApplicationMappingPath => ActiveApplicationProfile?.ExecutablePath;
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

    public void AddApplicationMapping(string executablePath)
    {
        if (SelectedDevice is not { } device || !File.Exists(executablePath) ||
            !string.Equals(Path.GetExtension(executablePath), ".exe", StringComparison.OrdinalIgnoreCase)) return;

        string path = Path.GetFullPath(executablePath);
        var profile = device.ApplicationButtonProfiles.FirstOrDefault(candidate => candidate.Matches(path));
        if (profile == null)
        {
            profile = new ApplicationButtonProfile { ExecutablePath = path };
            var added = profile;
            _config.Update(_ => device.ApplicationButtonProfiles = [.. device.ApplicationButtonProfiles, added]);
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
            Set(RemoteButton.Left, ButtonTrigger.SingleClick, ButtonAction.CustomShortcut, "Alt+Left");
            Set(RemoteButton.Right, ButtonTrigger.SingleClick, ButtonAction.CustomShortcut, "Alt+Right");
            Set(RemoteButton.Left, ButtonTrigger.LongPress, ButtonAction.Disabled);
            Set(RemoteButton.Right, ButtonTrigger.LongPress, ButtonAction.Disabled);
            Set(RemoteButton.YouTube, ButtonTrigger.SingleClick, ButtonAction.Refresh);
            Set(RemoteButton.Netflix, ButtonTrigger.SingleClick, ButtonAction.CloseWindow);
        });
        CloseEditor();
        LoadMappings();

        void Set(RemoteButton button, ButtonTrigger trigger, ButtonAction action, string? shortcut = null)
        {
            if (profile.OverridesTrigger(button, trigger)) return;
            var inherited = device.ResolveButtonMapping(button, null) ?? new ButtonMapping { Button = button };
            var edited = profile.Resolve(inherited).Clone();
            edited.SetConfiguredAction(trigger, new ConfiguredButtonAction { Action = action, Shortcut = shortcut });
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

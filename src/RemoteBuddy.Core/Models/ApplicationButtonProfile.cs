// Copyright (C) 2026 Remote Buddy Contributors
// SPDX-License-Identifier: GPL-3.0-only

namespace RemoteBuddy.Core.Models;

public sealed class ApplicationButtonProfile
{
    public string ExecutablePath { get; set; } = string.Empty;
    public List<ButtonMapping> Overrides { get; set; } = [];

    public bool Matches(string? path) => !string.IsNullOrEmpty(path) &&
        string.Equals(ExecutablePath, path, StringComparison.OrdinalIgnoreCase);

    public ButtonMapping Resolve(ButtonMapping inherited) => Resolve(inherited, out _);

    internal ButtonMapping Resolve(ButtonMapping inherited, out bool usesOverride)
    {
        var overrides = Overrides.FirstOrDefault(mapping => mapping.Button == inherited.Button);
        if (overrides == null || (overrides.SingleClick == null && overrides.DoubleClick == null && overrides.LongPress == null))
        {
            usesOverride = false;
            return inherited;
        }

        usesOverride = true;
        return new ButtonMapping
        {
            Button = inherited.Button,
            SingleClick = overrides.SingleClick ?? inherited.SingleClick,
            DoubleClick = overrides.DoubleClick ?? inherited.DoubleClick,
            LongPress = overrides.LongPress ?? inherited.LongPress
        };
    }

    public void SaveButton(ButtonMapping inherited, ButtonMapping edited)
    {
        var overrides = new ButtonMapping
        {
            Button = edited.Button,
            SingleClick = Difference(ButtonTrigger.SingleClick),
            DoubleClick = Difference(ButtonTrigger.DoubleClick),
            LongPress = Difference(ButtonTrigger.LongPress)
        };
        var updated = Overrides.Where(mapping => mapping.Button != edited.Button).ToList();
        if (overrides.SingleClick != null || overrides.DoubleClick != null || overrides.LongPress != null)
            updated.Add(overrides);
        Overrides = updated;

        ConfiguredButtonAction? Difference(ButtonTrigger trigger)
        {
            var action = edited.GetConfiguredAction(trigger);
            return action.Equals(inherited.GetConfiguredAction(trigger)) ? null : action.Clone();
        }
    }

    public bool OverridesTrigger(RemoteButton button, ButtonTrigger trigger)
    {
        var mapping = Overrides.FirstOrDefault(mapping => mapping.Button == button);
        return trigger switch
        {
            ButtonTrigger.SingleClick => mapping?.SingleClick != null,
            ButtonTrigger.DoubleClick => mapping?.DoubleClick != null,
            ButtonTrigger.LongPress => mapping?.LongPress != null,
            _ => false
        };
    }

    public ApplicationButtonProfile Clone() => new()
    {
        ExecutablePath = ExecutablePath,
        Overrides = Overrides.Select(mapping => new ButtonMapping
        {
            Button = mapping.Button,
            SingleClick = mapping.SingleClick?.Clone(),
            DoubleClick = mapping.DoubleClick?.Clone(),
            LongPress = mapping.LongPress?.Clone()
        }).ToList()
    };
}

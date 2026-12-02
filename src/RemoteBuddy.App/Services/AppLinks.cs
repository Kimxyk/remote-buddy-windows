// Copyright (C) 2026 Remote Buddy Contributors
// SPDX-License-Identifier: GPL-3.0-only

namespace RemoteBuddy.App.Services;

internal static class AppLinks
{
    internal const string WebsiteUrl = "https://remote.zfdang.com";
    internal const string GitHubUrl = "https://github.com/zfdang/remote-buddy-windows";
    internal const string DevicesFaqUrl = "https://remote.zfdang.com/faq.html#hardware";
    internal const string InputMethodsFaqUrl = "https://remote.zfdang.com/faq.html#input-methods";
    internal const string ButtonMappingFaqUrl = "https://remote.zfdang.com/faq.html#button-mapping";
    internal const string ApplicationIntegrationFaqUrl = "https://remote.zfdang.com/faq.html#integrations";

    internal static void OpenExternalUrl(string? url)
    {
        if (!string.IsNullOrWhiteSpace(url)) WindowsApplicationLauncher.OpenUrl(url);
    }
}

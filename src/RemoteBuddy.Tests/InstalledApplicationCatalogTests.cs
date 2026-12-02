// Copyright (C) 2026 Remote Buddy Contributors
// SPDX-License-Identifier: GPL-3.0-only

using System.Reflection;
using RemoteBuddy.App.ViewModels;
using Xunit;

namespace RemoteBuddy.Tests;

public class InstalledApplicationCatalogTests
{
    [Fact]
    public void GetInstalledApplications_ReturnsExecutablePaths()
    {
        var catalogType = typeof(MappingViewModel).Assembly
            .GetType("RemoteBuddy.App.Services.InstalledApplicationCatalog");
        Assert.NotNull(catalogType);

        var method = catalogType!.GetMethod("GetInstalledApplications", BindingFlags.Public | BindingFlags.Static);
        Assert.NotNull(method);

        var result = method!.Invoke(null, [true]) as System.Collections.IEnumerable;
        Assert.NotNull(result);

        var apps = result!.Cast<object>().ToList();
        Assert.NotEmpty(apps);

        foreach (var app in apps)
        {
            string? path = app.GetType().GetProperty("ExecutablePath")?.GetValue(app) as string;
            Assert.False(string.IsNullOrWhiteSpace(path));
            Assert.True(File.Exists(path), $"Catalog returned a missing executable: {path}");
        }
    }
}

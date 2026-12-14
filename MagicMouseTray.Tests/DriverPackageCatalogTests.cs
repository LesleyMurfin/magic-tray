// SPDX-License-Identifier: MIT
using MagicMouseTray;
using Xunit;

namespace MagicMouseTray.Tests;

public class DriverPackageCatalogTests
{
    [Fact]
    public void Catalog_IsSoleUrlSource_ExpectedConstants()
    {
        Assert.Equal("https://github.com/tealtadpole/MagicMouse2DriversWin11x64",
            DriverPackageCatalog.TealtadpolePageUrl);
        Assert.Equal(
            "https://raw.githubusercontent.com/tealtadpole/MagicMouse2DriversWin11x64/master/AppleWirelessMouse/AppleWirelessMouse.inf",
            DriverPackageCatalog.TealtadpoleRawInfUrl);
        Assert.Equal("https://github.com/LesleyMurfin/magic-mouse-v3-windows-fix",
            DriverPackageCatalog.V3RepoUrl);
        Assert.Equal("v2-kmdf-driver/Install-KMDF.cmd",
            DriverPackageCatalog.KmdfInstallCmdRelativePath);
        Assert.Equal("v2-kmdf-driver/Uninstall-KMDF.cmd",
            DriverPackageCatalog.KmdfUninstallCmdRelativePath);
        Assert.Equal("scripts/kbd-patch-cachedservices.ps1",
            DriverPackageCatalog.KeyboardPatchScriptPath);
        Assert.Equal("MagicMouseDriver", DriverPackageCatalog.PatchedKmdfServiceName);
        Assert.Equal("MagicMouseDriver.sys", DriverPackageCatalog.PatchedKmdfSysFileName);
        Assert.Equal("v1-binary-patch/installer/Install-MagicMousePatch.ps1",
            DriverPackageCatalog.PathAInstallScriptRelativePath);
        Assert.Equal("v1-binary-patch/installer/Uninstall-MagicMousePatch.ps1",
            DriverPackageCatalog.PathAUninstallScriptRelativePath);
    }

    [Fact]
    public void Catalog_0323_NeverPathA()
    {
        Assert.DoesNotContain("Install-MagicMousePatch", DriverPackageCatalog.KmdfInstallCmdRelativePath);
        Assert.DoesNotContain("v1-binary-patch", DriverPackageCatalog.KmdfInstallCmdRelativePath);
        Assert.DoesNotContain("applewirelessmouse.sys", DriverPackageCatalog.KmdfInstallCmdRelativePath);
        Assert.DoesNotContain("Install-MagicMousePatch", DriverPackageCatalog.V3RepoUrl);
        Assert.Equal("Install-KMDF.cmd", DriverPackageCatalog.KmdfOneClickName);
        Assert.Equal("Uninstall-KMDF.cmd", DriverPackageCatalog.KmdfUninstallCmdName);
        Assert.DoesNotContain("FLIP:NoFilter", DriverPackageCatalog.KmdfUninstallCmdRelativePath);
        // The archive the installer downloads, extracts and runs elevated is
        // addressed by the catalogue's pinned commit, never by a branch head.
        Assert.Equal(
            $"https://github.com/LesleyMurfin/magic-mouse-v3-windows-fix/archive/{DriverPackageCatalog.V3RepoCommit}.zip",
            DriverPackageCatalog.V3ZipUrl);
    }

    [Fact]
    public void Catalog_PathA_ScriptPath_IsBinaryPatch_NotKmdf()
    {
        Assert.Contains("Install-MagicMousePatch", DriverPackageCatalog.PathAInstallScriptRelativePath);
        Assert.Contains("v1-binary-patch", DriverPackageCatalog.PathAInstallScriptRelativePath);
        Assert.DoesNotContain("Install-MagicMousePatch", DriverPackageCatalog.KmdfInstallCmdRelativePath);
        Assert.DoesNotContain("v1-binary-patch", DriverPackageCatalog.KmdfInstallCmdRelativePath);
        Assert.DoesNotContain("Install-KMDF", DriverPackageCatalog.PathAInstallScriptRelativePath);
        Assert.Equal("Install-MagicMousePatch.ps1", DriverPackageCatalog.PathAInstallScriptName);
        Assert.Equal("Uninstall-MagicMousePatch.ps1", DriverPackageCatalog.PathAUninstallScriptName);
        Assert.DoesNotContain("Uninstall-KMDF", DriverPackageCatalog.PathAUninstallScriptRelativePath);
    }

    [Fact]
    public void IsPathAInstaller_RecognizesPatchScript_NotKmdf()
    {
        Assert.True(DriverInstaller.IsPathAInstaller("v1-binary-patch/installer/Install-MagicMousePatch.ps1"));
        Assert.True(DriverInstaller.IsPathAInstaller(@"C:\cache\v1-binary-patch\installer\Install-MagicMousePatch.ps1"));
        Assert.False(DriverInstaller.IsPathAInstaller("v2-kmdf-driver/Install-KMDF.cmd"));
        Assert.True(DriverInstaller.IsKmdfOneClick("v2-kmdf-driver/Install-KMDF.cmd"));
        Assert.False(DriverInstaller.IsKmdfOneClick("v2-kmdf-driver/Install-KMDF.ps1"));
        Assert.False(DriverInstaller.IsKmdfOneClick("v1-binary-patch/installer/Install-MagicMousePatch.ps1"));
        Assert.True(DriverInstaller.IsKmdfUninstall("v2-kmdf-driver/Uninstall-KMDF.cmd"));
        Assert.False(DriverInstaller.IsKmdfUninstall("v2-kmdf-driver/Install-KMDF.cmd"));
        Assert.False(DriverInstaller.IsKmdfOneClick("v2-kmdf-driver/Uninstall-KMDF.cmd"));
        Assert.False(DriverInstaller.IsKmdfUninstall("v1-binary-patch/installer/Uninstall-MagicMousePatch.ps1"));
    }

    [Fact]
    public void FindKmdfOneClick_UsesV2Script_IgnoresPathA()
    {
        var root = Path.Combine(Path.GetTempPath(), "mm-tray-up-" + Guid.NewGuid().ToString("N"));
        try
        {
            var v2 = Path.Combine(root, "magic-mouse-v3-windows-fix-main", "v2-kmdf-driver");
            var pathA = Path.Combine(root, "magic-mouse-v3-windows-fix-main", "v1-binary-patch", "installer");
            Directory.CreateDirectory(v2);
            Directory.CreateDirectory(pathA);
            var kmdf = Path.Combine(v2, "Install-KMDF.cmd");
            File.WriteAllText(kmdf, "@echo off");
            File.WriteAllText(Path.Combine(v2, "Install-KMDF.ps1"), "# not the entry point");
            File.WriteAllText(Path.Combine(pathA, "Install-MagicMousePatch.ps1"), "# PATH-A forbidden");

            Assert.Equal(kmdf, DriverInstaller.FindKmdfOneClick(root, "v2-kmdf-driver/Install-KMDF.cmd"));
            Assert.Equal(kmdf, DriverInstaller.FindKmdfOneClick(root, "v2-kmdf-driver"));
            Assert.Equal(kmdf, DriverInstaller.FindKmdfOneClick(
                root, "v1-binary-patch/installer/Install-MagicMousePatch.ps1"));
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void FindKmdfOneClick_PathAOnly_ReturnsNull_DoesNotFallBack()
    {
        var root = Path.Combine(Path.GetTempPath(), "mm-tray-patha-" + Guid.NewGuid().ToString("N"));
        try
        {
            var pathA = Path.Combine(root, "magic-mouse-v3-windows-fix-main", "v1-binary-patch", "installer");
            Directory.CreateDirectory(pathA);
            Directory.CreateDirectory(Path.Combine(root, "magic-mouse-v3-windows-fix-main", "v2-kmdf-driver"));
            var patch = Path.Combine(pathA, "Install-MagicMousePatch.ps1");
            File.WriteAllText(patch, "# PATH-A");

            Assert.Null(DriverInstaller.FindKmdfOneClick(root, "v2-kmdf-driver"));
            Assert.Null(DriverInstaller.FindKmdfOneClick(root, ""));
            Assert.Null(DriverInstaller.FindKmdfOneClick(
                root, "v1-binary-patch/installer/Install-MagicMousePatch.ps1"));
            Assert.Equal(patch, DriverInstaller.FindPathAInstaller(
                root, DriverPackageCatalog.PathAInstallScriptRelativePath));
            Assert.True(DriverInstaller.IsPathAInstaller(patch));
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void FindPathAInstaller_UsesPatchScript_IgnoresKmdf()
    {
        var root = Path.Combine(Path.GetTempPath(), "mm-tray-patha-offer-" + Guid.NewGuid().ToString("N"));
        try
        {
            var v2 = Path.Combine(root, "magic-mouse-v3-windows-fix-main", "v2-kmdf-driver");
            var pathA = Path.Combine(root, "magic-mouse-v3-windows-fix-main", "v1-binary-patch", "installer");
            Directory.CreateDirectory(v2);
            Directory.CreateDirectory(pathA);
            var kmdf = Path.Combine(v2, "Install-KMDF.cmd");
            var patch = Path.Combine(pathA, "Install-MagicMousePatch.ps1");
            var uninstall = Path.Combine(pathA, "Uninstall-MagicMousePatch.ps1");
            File.WriteAllText(kmdf, "@echo off");
            File.WriteAllText(patch, "# PathA offer");
            File.WriteAllText(uninstall, "# PathA uninstall");

            Assert.Equal(patch, DriverInstaller.FindPathAInstaller(
                root, DriverPackageCatalog.PathAInstallScriptRelativePath));
            Assert.Equal(patch, DriverInstaller.FindPathAInstaller(root, "v2-kmdf-driver/Install-KMDF.cmd"));
            Assert.Equal(patch, DriverInstaller.FindPathAInstaller(root, ""));
            Assert.NotEqual(kmdf, DriverInstaller.FindPathAInstaller(
                root, DriverPackageCatalog.PathAInstallScriptRelativePath));
            Assert.Equal(uninstall, DriverInstaller.FindPathAUninstaller(root));
            Assert.NotEqual(patch, DriverInstaller.FindPathAUninstaller(root));
            Assert.True(DriverInstaller.IsPathAInstaller(patch));
            Assert.Equal(kmdf, DriverInstaller.FindKmdfOneClick(
                root, DriverPackageCatalog.PathAInstallScriptRelativePath));
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void FindPathAInstaller_KmdfOnly_ReturnsNull_DoesNotFallBack()
    {
        var root = Path.Combine(Path.GetTempPath(), "mm-tray-kmdf-only-" + Guid.NewGuid().ToString("N"));
        try
        {
            var v2 = Path.Combine(root, "magic-mouse-v3-windows-fix-main", "v2-kmdf-driver");
            Directory.CreateDirectory(v2);
            File.WriteAllText(Path.Combine(v2, "Install-KMDF.cmd"), "@echo off");

            Assert.Null(DriverInstaller.FindPathAInstaller(root, DriverPackageCatalog.PathAInstallScriptRelativePath));
            Assert.Null(DriverInstaller.FindPathAInstaller(root, "v2-kmdf-driver/Install-KMDF.cmd"));
            Assert.Null(DriverInstaller.FindPathAUninstaller(root));
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void FindKmdfOneClick_EmptyV2_ReturnsNull_DoesNotInventBindScript()
    {
        var root = Path.Combine(Path.GetTempPath(), "mm-tray-empty-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.Combine(root, "magic-mouse-v3-windows-fix-main", "v2-kmdf-driver"));
            Assert.Null(DriverInstaller.FindKmdfOneClick(root, "v2-kmdf-driver/Install-KMDF.cmd"));
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void ParseMacFromInstance_ReadsBthenumTail()
    {
        Assert.Equal("e806884b0741",
            DriverInstaller.ParseMacFromInstance("9&73b8b28&0&E806884B0741_C00000000"));
        Assert.Null(DriverInstaller.ParseMacFromInstance("no-mac-here"));
    }

    [Fact]
    public void FindKmdfUninstaller_LooksUpUninstallKmdfCmd()
    {
        var root = Path.Combine(Path.GetTempPath(), "mm-tray-stock-" + Guid.NewGuid().ToString("N"));
        try
        {
            var v2 = Path.Combine(root, "magic-mouse-v3-windows-fix-main", "v2-kmdf-driver");
            var pathA = Path.Combine(root, "magic-mouse-v3-windows-fix-main", "v1-binary-patch", "installer");
            Directory.CreateDirectory(v2);
            Directory.CreateDirectory(pathA);
            var kmdfInstall = Path.Combine(v2, "Install-KMDF.cmd");
            var kmdfUninstall = Path.Combine(v2, "Uninstall-KMDF.cmd");
            var pathAUninstall = Path.Combine(pathA, "Uninstall-MagicMousePatch.ps1");
            File.WriteAllText(kmdfInstall, "@echo off");
            File.WriteAllText(kmdfUninstall, "@echo off");
            File.WriteAllText(pathAUninstall, "# PathA uninstall");

            Assert.Equal(kmdfUninstall, DriverInstaller.FindKmdfUninstaller(root));
            Assert.Equal(pathAUninstall, DriverInstaller.FindPathAUninstaller(root));
            Assert.NotEqual(kmdfInstall, DriverInstaller.FindKmdfUninstaller(root));
            Assert.Equal(kmdfInstall, DriverInstaller.FindKmdfOneClick(
                root, DriverPackageCatalog.KmdfInstallCmdRelativePath));
            Assert.True(DriverInstaller.IsKmdfUninstall(kmdfUninstall));
            Assert.False(DriverInstaller.IsKmdfUninstall(kmdfInstall));
            Assert.False(DriverInstaller.IsKmdfOneClick(kmdfUninstall));
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void FindKmdfUninstaller_PathAOnly_ReturnsNull()
    {
        var root = Path.Combine(Path.GetTempPath(), "mm-tray-stock-patha-" + Guid.NewGuid().ToString("N"));
        try
        {
            var pathA = Path.Combine(root, "magic-mouse-v3-windows-fix-main", "v1-binary-patch", "installer");
            Directory.CreateDirectory(pathA);
            File.WriteAllText(Path.Combine(pathA, "Uninstall-MagicMousePatch.ps1"), "# PathA");

            Assert.Null(DriverInstaller.FindKmdfUninstaller(root));
            Assert.NotNull(DriverInstaller.FindPathAUninstaller(root));
        }
        finally
        {
            if (Directory.Exists(root))
                Directory.Delete(root, recursive: true);
        }
    }

    [Fact]
    public void V1V2BootCamp_StillOpensTealtadpolePage()
    {
        Assert.Equal(DriverPackageCatalog.TealtadpolePageUrl, DriverInstaller.V1V2BootCampPageUrl);
        Assert.Contains("tealtadpole", DriverInstaller.V1V2BootCampPageUrl, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Install-KMDF", DriverInstaller.V1V2BootCampPageUrl);
    }

    [Fact]
    public void TrackpadV1BootCamp_UrlIsAppleWirelessTrackpadFolder()
    {
        Assert.Equal(
            "https://github.com/tealtadpole/MagicMouse2DriversWin11x64/tree/master/AppleWirelessTrackpad",
            DriverPackageCatalog.TealtadpoleTrackpadPageUrl);
        Assert.Equal(
            DriverPackageCatalog.TealtadpoleTrackpadPageUrl,
            DriverInstaller.TrackpadV1BootCampPageUrl);
        Assert.Contains("AppleWirelessTrackpad", DriverInstaller.TrackpadV1BootCampPageUrl, StringComparison.Ordinal);
        Assert.Contains("AppleWirelessTrackpad", DriverPackageCatalog.TealtadpoleTrackpadRawInfUrl, StringComparison.Ordinal);
        Assert.Equal("AppleWirelessTrackpad/AppleWirelessTrackpad.inf",
            DriverPackageCatalog.TealtadpoleTrackpadInfPathInRepo);
        Assert.Equal("applewtp", DriverPackageCatalog.AppleTrackpadFilterServiceName);

        Assert.NotEqual(DriverPackageCatalog.TealtadpoleRawInfUrl, DriverPackageCatalog.TealtadpoleTrackpadRawInfUrl);
        Assert.DoesNotContain("AppleWirelessMouse", DriverInstaller.TrackpadV1BootCampPageUrl, StringComparison.Ordinal);
        Assert.DoesNotContain("AppleWirelessMouse", DriverPackageCatalog.TealtadpoleTrackpadRawInfUrl, StringComparison.Ordinal);
    }

    [Fact]
    public void TrackpadV1BootCamp_Plan_030E_NeverKmdfPathAOrPnputil()
    {
        Assert.True(DriverInstaller.IsTrackpadV1BootCampPid("030e"));
        Assert.True(DriverInstaller.IsTrackpadV1BootCampPid("030E"));
        var plan = DriverInstaller.PlanTrackpadV1BootCamp("030E");
        Assert.Equal("030e", plan.Pid);
        Assert.Equal(DriverInstaller.TrackpadV1BootCampPageUrl, plan.Url);
        Assert.Contains("AppleWirelessTrackpad", plan.Url, StringComparison.Ordinal);

        Assert.Contains("applewtp", plan.Prompt, StringComparison.Ordinal);
        Assert.Contains("Boot Camp", plan.Prompt, StringComparison.Ordinal);
        Assert.Contains("030E", plan.Prompt, StringComparison.Ordinal);
        Assert.Contains("Test Mode is not required", plan.Prompt, StringComparison.Ordinal);
        Assert.Contains("Cancel aborts", plan.Prompt, StringComparison.Ordinal);

        foreach (var forbidden in DriverInstaller.TrackpadV1BootCampForbiddenNames)
        {
            Assert.DoesNotContain(forbidden, plan.Url, StringComparison.OrdinalIgnoreCase);
            if (forbidden == "pnputil")
                continue;
            Assert.DoesNotContain(forbidden, plan.Prompt, StringComparison.OrdinalIgnoreCase);
        }
        Assert.DoesNotContain("Install-KMDF", plan.Url, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Install-KMDF", plan.Prompt, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Install-MagicMousePatch", plan.Url, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Install-MagicMousePatch", plan.Prompt, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Uninstall-KMDF", plan.Url, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("PathA", plan.Url, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("PathA", plan.Prompt, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("TrackpadPtp", plan.Url, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("TrackpadPtp", plan.Prompt, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("does not run pnputil", plan.Prompt, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("0265")]
    [InlineData("0324")]
    [InlineData("0323")]
    [InlineData("030d")]
    [InlineData("")]
    public void TrackpadV1BootCamp_NotOfferedForNon030E(string pid)
    {
        Assert.False(DriverInstaller.IsTrackpadV1BootCampPid(pid));
        var ex = Assert.Throws<InvalidOperationException>(
            () => DriverInstaller.PlanTrackpadV1BootCamp(pid));
        Assert.Contains("030E", ex.Message, StringComparison.Ordinal);
        Assert.Contains("0265", ex.Message, StringComparison.Ordinal);
        Assert.Contains("0324", ex.Message, StringComparison.Ordinal);
        Assert.Contains("Install-KMDF.cmd", ex.Message, StringComparison.Ordinal);
        Assert.Contains("Install-MagicMousePatch", ex.Message, StringComparison.Ordinal);
        Assert.Contains("pnputil", ex.Message, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(DeviceKind.MagicTrackpadV1, "030e", true)]
    [InlineData(DeviceKind.MagicTrackpadV1, "030E", true)]
    [InlineData(DeviceKind.MagicTrackpadV2, "0265", false)]
    [InlineData(DeviceKind.MagicTrackpadV3, "0324", false)]
    [InlineData(DeviceKind.MagicMouseV3, "0323", false)]
    [InlineData(DeviceKind.MagicMouseV1, "030d", false)]
    [InlineData(DeviceKind.MagicKeyboard, "0239", false)]
    public void TrackpadV1BootCamp_TrayOffer_OnlyMagicTrackpadV1(DeviceKind kind, string pid, bool expected)
    {
        Assert.Equal(expected, TrayMenu.ShowTrackpadV1BootCamp(kind, pid));
        Assert.False(TrayMenu.IsV3(kind, pid) && expected);
    }

    [Theory]
    [InlineData("030d")]
    [InlineData("030D")]
    [InlineData("0269")]
    [InlineData("0310")]
    public void V1V2StockRestore_IsPidScoped_NeverRuns0323Scripts(string pid)
    {
        Assert.True(DriverInstaller.IsV1V2StockPid(pid));
        var plan = DriverInstaller.PlanV1V2StockRestore(pid);
        Assert.Equal(pid.ToLowerInvariant(), plan.Pid);
        Assert.Empty(plan.ExternalScripts);
        Assert.Contains("HidBth", plan.Prompt, StringComparison.Ordinal);
        Assert.Contains("Apple filter", plan.Prompt, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Test Mode is not required", plan.Prompt, StringComparison.Ordinal);
        Assert.Contains("Cancel aborts", plan.Prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("0323", plan.Prompt, StringComparison.Ordinal);
        Assert.DoesNotContain("KMDF", plan.Prompt, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("FLIP", plan.Prompt, StringComparison.OrdinalIgnoreCase);

        Assert.Contains(pid.ToLowerInvariant(), plan.UnbindScript, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("applewirelessmouse", plan.UnbindScript, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("_PID&", plan.UnbindScript, StringComparison.Ordinal);
        Assert.DoesNotContain("0323", plan.UnbindScript, StringComparison.Ordinal);
        foreach (var forbidden in DriverInstaller.V1V2StockForbiddenNames)
            Assert.DoesNotContain(forbidden, plan.UnbindScript, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Install-KMDF.cmd", plan.UnbindScript, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Uninstall-KMDF.cmd", plan.UnbindScript, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Install-MagicMousePatch", plan.UnbindScript, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Uninstall-MagicMousePatch", plan.UnbindScript, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("FLIP:NoFilter", plan.UnbindScript, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("OfferV3StockRestore", plan.UnbindScript, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("0323")]
    [InlineData("0239")]
    [InlineData("")]
    public void V1V2StockRestore_RejectsNonV1V2Pid(string pid)
    {
        Assert.False(DriverInstaller.IsV1V2StockPid(pid));
        var ex = Assert.Throws<InvalidOperationException>(() => DriverInstaller.PlanV1V2StockRestore(pid));
        Assert.Contains("030d", ex.Message, StringComparison.OrdinalIgnoreCase);
        Assert.Contains("Install-KMDF.cmd", ex.Message, StringComparison.Ordinal);
        Assert.Contains("Uninstall-KMDF.cmd", ex.Message, StringComparison.Ordinal);
        Assert.Contains("Install-MagicMousePatch", ex.Message, StringComparison.Ordinal);
        Assert.Contains("Uninstall-MagicMousePatch", ex.Message, StringComparison.Ordinal);
        Assert.Contains("FLIP:NoFilter", ex.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void V1V2StockRestore_ExecuteRefuses0323Scripts()
    {
        var basePlan = DriverInstaller.PlanV1V2StockRestore("030d");
        var withScripts = basePlan with { ExternalScripts = ["Uninstall-KMDF.cmd"] };
        var scriptsEx = Assert.Throws<InvalidOperationException>(
            () => DriverInstaller.ExecuteV1V2StockRestore(withScripts));
        Assert.Contains("0323", scriptsEx.Message, StringComparison.Ordinal);

        var withFlip = basePlan with { UnbindScript = "FLIP:NoFilter" };
        var flipEx = Assert.Throws<InvalidOperationException>(
            () => DriverInstaller.ExecuteV1V2StockRestore(withFlip));
        Assert.Contains("FLIP:NoFilter", flipEx.Message, StringComparison.Ordinal);

        var withKmdf = basePlan with { UnbindScript = "Uninstall-KMDF.cmd" };
        var kmdfEx = Assert.Throws<InvalidOperationException>(
            () => DriverInstaller.ExecuteV1V2StockRestore(withKmdf));
        Assert.Contains("Uninstall-KMDF.cmd", kmdfEx.Message, StringComparison.Ordinal);
    }

    [Fact]
    public void KeyboardSdpPatch_PromptStatesEveryCostBeforeTheUserAgrees()
    {
        var text = DriverInstaller.KeyboardSdpPatchPrompt("e806884b0741");

        Assert.Contains("scripts/kbd-patch-cachedservices.ps1 -Mac e806884b0741", text,
            StringComparison.Ordinal);
        Assert.Contains("Bluetooth SDP cache entry", text, StringComparison.Ordinal);
        Assert.Contains("battery", text, StringComparison.Ordinal);
        Assert.Contains("one administrator approval", text, StringComparison.Ordinal);
        Assert.Contains("changes nothing else", text, StringComparison.Ordinal);
        Assert.Contains("\"Undo battery fix\" in the tray menu puts it back", text,
            StringComparison.Ordinal);
        Assert.Contains("Cancel aborts", text, StringComparison.Ordinal);
    }

    // The exit codes the script defines, in the words they turn into here.
    [Fact]
    public void KeyboardSdpPatch_FailureNamesTheOutcomeAndTheLog()
    {
        var noRecord = DriverInstaller.KeyboardSdpFailureMessage(
            DriverInstaller.KeyboardPatchExitNoRecord, @"C:\logs\kbd-patch.log", null);
        Assert.Contains("No Bluetooth record for this keyboard carries the battery report",
            noRecord, StringComparison.Ordinal);
        Assert.Contains("so nothing was changed", noRecord, StringComparison.Ordinal);
        Assert.Contains(@"Log: C:\logs\kbd-patch.log", noRecord, StringComparison.Ordinal);

        var unknownShape = DriverInstaller.KeyboardSdpFailureMessage(
            DriverInstaller.KeyboardPatchExitNotPatched,
            @"C:\logs\kbd-patch.log",
            "[CachedServices\\00010000] bytes around RID 0x47");
        Assert.Contains("could be unlocked", unknownShape, StringComparison.Ordinal);
        // the tail is quoted, because the elevated console is hidden and this
        // dialog is the only place the script's own words can appear
        Assert.Contains("bytes around RID 0x47", unknownShape, StringComparison.Ordinal);

        // An exit code this app does not know is reported as itself, never
        // dressed up as a cause it cannot prove - and never as an untouched
        // registry either: an unnamed code includes PowerShell's own 1, which
        // can land before the registry was opened or after one blob was
        // rewritten.
        var unknownCode = DriverInstaller.KeyboardSdpFailureMessage(7, @"C:\logs\x.log", null);
        Assert.Contains("exit code 7", unknownCode, StringComparison.Ordinal);
        Assert.DoesNotContain("No Bluetooth record", unknownCode, StringComparison.Ordinal);
        Assert.DoesNotContain("could be unlocked", unknownCode, StringComparison.Ordinal);
        Assert.Contains("before it could report", unknownCode, StringComparison.Ordinal);
        Assert.Contains("may already carry the unlock", unknownCode, StringComparison.Ordinal);
        Assert.Contains("backed up", unknownCode, StringComparison.Ordinal);
    }

    // A throw out of the elevated run - the 5-minute timeout kills the process
    // tree mid-loop, so it can stop after one record was rewritten and before
    // the next - leaves the state an unnamed exit code leaves, and has to say
    // as much: where the log is, that part of the cache may already carry the
    // unlock, and where the originals are. The exception's own words are kept
    // on top, never instead.
    [Fact]
    public void KeyboardSdpPatch_AThrownRunSaysAsMuchAsAnUnnamedExitCode()
    {
        var text = DriverInstaller.KeyboardSdpFailureMessage(
            "powershell.exe timed out.", @"C:\logs\kbd-patch.log", "SUMMARY patched=1 blocked=0");

        Assert.Contains("powershell.exe timed out.", text, StringComparison.Ordinal);
        Assert.Contains("may already carry the unlock", text, StringComparison.Ordinal);
        Assert.Contains("backed up", text, StringComparison.Ordinal);
        Assert.Contains(@"Log: C:\logs\kbd-patch.log", text, StringComparison.Ordinal);
        Assert.Contains("SUMMARY patched=1 blocked=0", text, StringComparison.Ordinal);
    }

    // Both halves of "it already worked": the state where nothing ran, and the
    // state where the run just finished. Each has to name the radio cycle,
    // because the registry write alone never produces a percent - hidbth
    // re-reads CachedServices only when Bluetooth cycles.
    [Fact]
    public void KeyboardSdpPatch_BothOutcomesNameTheBluetoothCycle()
    {
        var already = DriverInstaller.KeyboardSdpAlreadyAppliedMessage();
        Assert.Contains("already in this keyboard's Bluetooth record", already,
            StringComparison.Ordinal);
        Assert.Contains("nothing was run", already, StringComparison.Ordinal);
        Assert.Contains("turn Bluetooth off", already, StringComparison.Ordinal);
        Assert.Contains("Re-pairing the keyboard erases the unlock", already,
            StringComparison.Ordinal);

        var done = DriverInstaller.KeyboardSdpNextStepMessage();
        Assert.Contains("turn Bluetooth off and on again", done, StringComparison.Ordinal);
        Assert.Contains("Running this again later is safe", done, StringComparison.Ordinal);
    }

    [Fact]
    public void KeyboardSdpPatch_LogTailIsTheLastLines_AndAMissingLogIsNotAnError()
    {
        var path = Path.Combine(Path.GetTempPath(), $"mt-kbd-patch-{Guid.NewGuid():N}.log");
        Assert.Null(DriverInstaller.ReadPatchLogTail(path));

        try
        {
            File.WriteAllLines(path, ["one", "two", "three", "four"]);
            var tail = DriverInstaller.ReadPatchLogTail(path, maxLines: 2);
            Assert.Equal("three\nfour", tail);
            Assert.Equal("one\ntwo\nthree\nfour", DriverInstaller.ReadPatchLogTail(path, maxLines: 99));
        }
        finally
        {
            File.Delete(path);
        }
    }

    // The gate that decides whether the elevated script runs at all. It asks a
    // stricter question than the verdict the status rows read: not "is the
    // unlock there" but "is there anything left for the script to do", so it
    // skips only a finished cache - something patched, nothing unpatched. A
    // half-patched cache still holds a record the script would patch; a cache
    // holding a candidate record neither fingerprint decides still holds one
    // the script would report as blocked with its bytes (exit 4), and skipping
    // would mean the user never gets that dump. An empty census is no evidence
    // at all, and refusing to run on it would turn "I cannot tell" into "you
    // cannot have it". Asserted on the predicate rather than through
    // OfferKeyboardSdpPatch because that method reads the live registry and
    // shows message boxes.
    [Fact]
    public void KeyboardSdpPatch_OnlyAFullyPatchedCacheSkipsTheRun()
    {
        Assert.True(DriverInstaller.SkipsKeyboardSdpPatch(
            new SdpCacheCensus(Candidates: 2, Patched: 2, Stock: 0)));
        // half-patched - a re-pair rewrote one subkey
        Assert.False(DriverInstaller.SkipsKeyboardSdpPatch(
            new SdpCacheCensus(Candidates: 2, Patched: 1, Stock: 1)));
        // one patched record and one candidate the reader cannot decide: the
        // status row reads Applied here, and the run must still happen
        Assert.False(DriverInstaller.SkipsKeyboardSdpPatch(
            new SdpCacheCensus(Candidates: 2, Patched: 1, Stock: 0)));
        Assert.False(DriverInstaller.SkipsKeyboardSdpPatch(
            new SdpCacheCensus(Candidates: 2, Patched: 0, Stock: 2)));
        // an unreadable hive, or no candidate record at all
        Assert.False(DriverInstaller.SkipsKeyboardSdpPatch(default));
    }

    // Exit 4 is the run that unlocked some records and was blocked on another,
    // so the dialog has to name both halves.
    [Fact]
    public void KeyboardSdpPatch_PartialExitSaysHalfTheCacheIsUnlocked()
    {
        var partial = DriverInstaller.KeyboardSdpFailureMessage(
            DriverInstaller.KeyboardPatchExitPartial,
            @"C:\logs\kbd-patch.log",
            "SUMMARY patched=1 blocked=1");

        // what happened: part unlocked, part not
        Assert.Contains("Part of this keyboard's Bluetooth cache was unlocked", partial,
            StringComparison.Ordinal);
        Assert.Contains("but not all of it", partial, StringComparison.Ordinal);
        // never the "nothing was changed" of exits 2 and 3
        Assert.DoesNotContain("nothing was changed", partial, StringComparison.Ordinal);
        // the step that can still produce a percent, and the way to report the rest
        Assert.Contains("Turn Bluetooth off and on again", partial, StringComparison.Ordinal);
        Assert.Contains("please report the log below", partial, StringComparison.Ordinal);
        // never the noun: the script's own $blocked counts a whole unreadable
        // cache subkey as well as a record, and its messages avoid the word for
        // exactly that reason
        Assert.DoesNotContain("blocked record", partial, StringComparison.Ordinal);
        Assert.Contains(@"Log: C:\logs\kbd-patch.log", partial, StringComparison.Ordinal);
        Assert.Contains("SUMMARY patched=1 blocked=1", partial, StringComparison.Ordinal);
    }

    // Exit 5 is the run that never saw a record: the cache subkey would not
    // open. Its remedy is this PC's registry permissions, so it must not send
    // the user off to report a descriptor shape it never read.
    [Fact]
    public void KeyboardSdpPatch_UnreadableCacheIsNotADescriptorProblem()
    {
        var unreadable = DriverInstaller.KeyboardSdpFailureMessage(
            DriverInstaller.KeyboardPatchExitCacheUnreadable,
            @"C:\logs\kbd-patch.log",
            "NOT PATCHED. 2 cache subkey(s) could not be read");

        Assert.Contains("could be read", unreadable, StringComparison.Ordinal);
        Assert.Contains("permissions problem with this PC's registry", unreadable,
            StringComparison.Ordinal);
        Assert.Contains("not a fault of the keyboard", unreadable, StringComparison.Ordinal);
        // never the descriptor errand exit 3 sends the user on, and never a
        // promise of bytes the run never got to read
        Assert.DoesNotContain("descriptor", unreadable, StringComparison.Ordinal);
        Assert.DoesNotContain("bytes", unreadable, StringComparison.Ordinal);
        Assert.Contains("NOT PATCHED. 2 cache subkey(s) could not be read", unreadable,
            StringComparison.Ordinal);

        // and the permissions wording stays out of every other code
        foreach (var other in new[]
                 {
                     DriverInstaller.KeyboardPatchExitNoRecord,
                     DriverInstaller.KeyboardPatchExitNotPatched,
                     DriverInstaller.KeyboardPatchExitPartial,
                     7,
                 })
        {
            var text = DriverInstaller.KeyboardSdpFailureMessage(other, @"C:\logs\x.log", null);
            Assert.DoesNotContain("permissions problem", text, StringComparison.Ordinal);
        }

        // exit 3 now means examined-and-refused only, and says so
        var notPatched = DriverInstaller.KeyboardSdpFailureMessage(
            DriverInstaller.KeyboardPatchExitNotPatched, @"C:\logs\x.log", null);
        Assert.Contains("descriptor shape the unlock does not recognise", notPatched,
            StringComparison.Ordinal);
        Assert.DoesNotContain("whole cache entry", notPatched, StringComparison.Ordinal);
    }

    // The elevated identity can fail to write the log at all, and then the
    // dialog's "Log: <path>" points at a file that does not exist. Say so, so
    // the user reports the missing log instead of hunting for it.
    [Fact]
    public void KeyboardSdpPatch_FailureSaysWhenNoLogWasReadable()
    {
        var noLog = DriverInstaller.KeyboardSdpFailureMessage(
            DriverInstaller.KeyboardPatchExitNotPatched, @"C:\logs\kbd-patch.log", null);

        Assert.Contains("no readable log at that path", noLog, StringComparison.Ordinal);

        var withLog = DriverInstaller.KeyboardSdpFailureMessage(
            DriverInstaller.KeyboardPatchExitNotPatched, @"C:\logs\kbd-patch.log",
            "SUMMARY patched=0 blocked=2");
        Assert.DoesNotContain("no readable log", withLog, StringComparison.Ordinal);
        Assert.Contains("SUMMARY patched=0 blocked=2", withLog, StringComparison.Ordinal);
    }

    // The guard that decides whether the undo runs at all, and the mirror of
    // the patch guard: the one state with nothing to undo is the one state the
    // patch exists for. Asserted on the predicate rather than through
    // OfferKeyboardSdpRestore because that method reads the live registry and
    // shows message boxes.
    [Fact]
    public void KeyboardSdpRestore_OnlyANotAppliedReadBackSkipsTheRun()
    {
        Assert.True(DriverInstaller.SkipsKeyboardSdpRestore(SdpPatchState.NotApplied));
        Assert.False(DriverInstaller.SkipsKeyboardSdpRestore(SdpPatchState.Applied));
        // Unknown is no evidence, so the script runs and decides with its own
        // eyes - exactly as the patch offer does.
        Assert.False(DriverInstaller.SkipsKeyboardSdpRestore(SdpPatchState.Unknown));

        // The two guards are exact opposites wherever the read-back is
        // evidence at all, which is what makes one menu entry the undo of the
        // other. The patch guard reads the census and the undo reads the
        // verdict that census produces, so the two are compared through
        // CacheVerdict rather than through two hand-written states.
        var wholeCachePatched = new SdpCacheCensus(Candidates: 2, Patched: 2, Stock: 0);
        Assert.NotEqual(
            DriverInstaller.SkipsKeyboardSdpPatch(wholeCachePatched),
            DriverInstaller.SkipsKeyboardSdpRestore(
                SdpPatchReader.CacheVerdict(wholeCachePatched)));

        var nothingPatched = new SdpCacheCensus(Candidates: 2, Patched: 0, Stock: 2);
        Assert.NotEqual(
            DriverInstaller.SkipsKeyboardSdpPatch(nothingPatched),
            DriverInstaller.SkipsKeyboardSdpRestore(
                SdpPatchReader.CacheVerdict(nothingPatched)));
    }

    // The same exit numbers as a patch run, in the words an undo turns them
    // into: 2 is no backup to read, 3 is nothing put back, 4 is half and half.
    [Fact]
    public void KeyboardSdpRestore_FailureNamesItsOwnOutcomeAndTheLog()
    {
        var noBackup = DriverInstaller.KeyboardSdpRestoreFailureMessage(
            DriverInstaller.KeyboardPatchExitNoRecord, @"C:\logs\kbd-restore.log", null);
        Assert.Contains("No backup of this keyboard's original Bluetooth record was found",
            noBackup, StringComparison.Ordinal);
        Assert.Contains("nothing was changed", noBackup, StringComparison.Ordinal);
        Assert.Contains(@"Log: C:\logs\kbd-restore.log", noBackup, StringComparison.Ordinal);
        // a missing log reads as a missing log, not as an empty gap
        Assert.Contains("no readable log at that path", noBackup, StringComparison.Ordinal);

        var nonePutBack = DriverInstaller.KeyboardSdpRestoreFailureMessage(
            DriverInstaller.KeyboardPatchExitNotPatched, @"C:\logs\kbd-restore.log",
            "[CachedServices\\00010000] blocked by permissions");
        Assert.Contains("could be put back", nonePutBack, StringComparison.Ordinal);
        Assert.Contains("nothing was changed", nonePutBack, StringComparison.Ordinal);
        Assert.Contains("blocked by permissions", nonePutBack, StringComparison.Ordinal);

        var partial = DriverInstaller.KeyboardSdpRestoreFailureMessage(
            DriverInstaller.KeyboardPatchExitPartial, @"C:\logs\kbd-restore.log",
            "SUMMARY restored=1 blocked=1");
        Assert.Contains("back to its original record", partial, StringComparison.Ordinal);
        Assert.Contains("at least one record was blocked", partial, StringComparison.Ordinal);
        // never the "nothing was changed" of exits 2 and 3
        Assert.DoesNotContain("nothing was changed", partial, StringComparison.Ordinal);
        Assert.Contains("SUMMARY restored=1 blocked=1", partial, StringComparison.Ordinal);

        // An exit code this app does not know is reported as itself, never
        // dressed up as a cause it cannot prove - and never as an untouched
        // registry either.
        var unknownCode = DriverInstaller.KeyboardSdpRestoreFailureMessage(
            7, @"C:\logs\x.log", null);
        Assert.Contains("exit code 7", unknownCode, StringComparison.Ordinal);
        Assert.Contains("before it could report", unknownCode, StringComparison.Ordinal);
        Assert.DoesNotContain("No backup", unknownCode, StringComparison.Ordinal);
        Assert.DoesNotContain("could be put back", unknownCode, StringComparison.Ordinal);
        Assert.Contains(@"Log: C:\logs\x.log", unknownCode, StringComparison.Ordinal);

        // None of the four may read as success.
        foreach (var text in new[] { noBackup, nonePutBack, partial, unknownCode })
            Assert.DoesNotContain("is back in place", text, StringComparison.Ordinal);
    }

    // Everything the undo costs has to be on screen before the user agrees,
    // the loss of the battery percent most of all: that is the whole point of
    // the fix being undone.
    [Fact]
    public void KeyboardSdpRestore_PromptStatesEveryCostBeforeTheUserAgrees()
    {
        var text = DriverInstaller.KeyboardSdpRestorePrompt("e806884b0741");

        Assert.Contains("scripts/kbd-patch-cachedservices.ps1 -Mac e806884b0741 -Restore", text,
            StringComparison.Ordinal);
        Assert.Contains("original Bluetooth record back", text, StringComparison.Ordinal);
        Assert.Contains("backup", text, StringComparison.Ordinal);
        Assert.Contains("battery percent stops working", text, StringComparison.Ordinal);
        Assert.Contains("one administrator approval", text, StringComparison.Ordinal);
        Assert.Contains("Cancel aborts", text, StringComparison.Ordinal);
    }

    // The registry write alone changes nothing a user can see: hidbth re-reads
    // CachedServices only when the Bluetooth radio cycles, undo included.
    [Fact]
    public void KeyboardSdpRestore_DoneMessageNamesTheBluetoothCycle()
    {
        var done = DriverInstaller.KeyboardSdpRestoreDoneMessage();

        Assert.Contains("original Bluetooth record is back in place", done,
            StringComparison.Ordinal);
        Assert.Contains("turn Bluetooth off and on again", done, StringComparison.Ordinal);
        Assert.Contains("battery percent then stops being reported", done,
            StringComparison.Ordinal);

        var nothing = DriverInstaller.KeyboardSdpRestoreNothingToUndoMessage();
        Assert.Contains("nothing to undo", nothing, StringComparison.Ordinal);
        Assert.Contains("nothing was run", nothing, StringComparison.Ordinal);
    }

    // A restore run must never be read back later as a patch run, so the two
    // log names differ - and both live where the tray can read them.
    [Fact]
    public void KeyboardSdpRestore_LogPathIsItsOwnFileInTheTrayLogDir()
    {
        var restore = DriverInstaller.NewKeyboardRestoreLogPath();
        var patch = DriverInstaller.NewKeyboardPatchLogPath();

        Assert.NotEqual(patch, restore);
        Assert.Equal(Logger.LogDir, Path.GetDirectoryName(restore));
        Assert.StartsWith("kbd-restore-", Path.GetFileName(restore), StringComparison.Ordinal);
        Assert.EndsWith(".log", restore, StringComparison.Ordinal);
    }

    [Fact]
    public void PathAOnKmdf_WarnsThatWhqlAppleInfCanOutrankTheTestSignedKmdfPackage()
    {
        var text = DriverInstaller.KmdfDisplacementWarning();

        // the ranking mechanism, not just "this is risky"
        Assert.Contains("Windows ranks a WHQL-signed package above the test-signed KMDF package",
            text, StringComparison.Ordinal);
        Assert.Contains("0323", text, StringComparison.Ordinal);
        // a real possibility, never a promise
        Assert.Contains("can move it off", text, StringComparison.Ordinal);
        Assert.DoesNotContain("will move", text, StringComparison.Ordinal);
        // the concrete loss and the way back
        Assert.Contains("tunable scroll", text, StringComparison.Ordinal);
        Assert.Contains("battery", text, StringComparison.Ordinal);
        Assert.Contains("pick KMDF again in the tray", text, StringComparison.Ordinal);

        // shown to a user who has KMDF to lose, and to a caller that did not
        // say; never to a user already off KMDF
        Assert.True(DriverInstaller.WarnsKmdfDisplacement(DriverStatus.PatchedKmdf));
        Assert.True(DriverInstaller.WarnsKmdfDisplacement(null));
        Assert.False(DriverInstaller.WarnsKmdfDisplacement(DriverStatus.PathAPatched));
        Assert.False(DriverInstaller.WarnsKmdfDisplacement(DriverStatus.StockKmdf));
    }

    [Fact]
    public void DeclinedUacPrompt_IsTheNativeErrorCode_NotEveryElevationFailure()
    {
        // 1223 ERROR_CANCELLED is what ShellExecute reports when the user
        // clicks No, and the only signal that may downgrade an offer from
        // Failed to Cancelled. The message is localised, so the code decides.
        Assert.True(DriverInstaller.IsUacDeclined(new System.ComponentModel.Win32Exception(1223)));
        Assert.True(DriverInstaller.IsUacDeclined(
            new System.ComponentModel.Win32Exception(1223, "Der Vorgang wurde durch den Benutzer abgebrochen.")));

        // Elevation that was granted and then went wrong is still a failure:
        // 2 ERROR_FILE_NOT_FOUND, 740 ERROR_ELEVATION_REQUIRED, and
        // RunElevated's own timeout / non-zero-exit / no-process throws.
        Assert.False(DriverInstaller.IsUacDeclined(new System.ComponentModel.Win32Exception(2)));
        Assert.False(DriverInstaller.IsUacDeclined(new System.ComponentModel.Win32Exception(740)));
        Assert.False(DriverInstaller.IsUacDeclined(
            new InvalidOperationException("Install-KMDF.cmd exited 1.")));
        Assert.False(DriverInstaller.IsUacDeclined(
            new InvalidOperationException("Could not start elevated process (UAC cancelled?).")));
    }

    [Fact]
    public void V3StockRestore_SecondDeclineNamesTheHalfThatAlreadyRan()
    {
        var text = DriverInstaller.V3StockPartialRestoreMessage();

        // Both halves by name: one ran, one did not.
        Assert.Contains(DriverPackageCatalog.KmdfUninstallCmdRelativePath, text,
            StringComparison.Ordinal);
        Assert.Contains(DriverPackageCatalog.PathAUninstallScriptRelativePath, text,
            StringComparison.Ordinal);
        Assert.Contains("was declined", text, StringComparison.Ordinal);
        // the state the machine is actually in, and the way out
        Assert.Contains("not on stock HidBth yet", text, StringComparison.Ordinal);
        Assert.Contains("Run Stock again", text, StringComparison.Ordinal);
    }

    // Step 2 failing for a non-UAC reason leaves the same half-changed machine
    // as the declined prompt, so the message must still name the half that ran
    // and must carry the thrown reason: a 15-minute timeout and "exited 1" are
    // different problems and the reason is the only thing separating them.
    [Fact]
    public void V3StockRestore_PostStepOneFailureCarriesTheReasonWithThePartialState()
    {
        // RunElevated's own non-zero-exit text: it throws
        // $"{Path.GetFileName(fileName)} exited {p.ExitCode}.", and step 2 of
        // the Stock restore runs through powershell.exe.
        const string reason = "powershell.exe exited 1.";
        var text = DriverInstaller.V3StockPartialRestoreMessage(reason);

        Assert.Contains(DriverPackageCatalog.KmdfUninstallCmdRelativePath, text,
            StringComparison.Ordinal);
        Assert.Contains(DriverPackageCatalog.PathAUninstallScriptRelativePath, text,
            StringComparison.Ordinal);
        Assert.Contains("not on stock HidBth yet", text, StringComparison.Ordinal);
        Assert.Contains(reason, text, StringComparison.Ordinal);
        // It did not claim a decline it never observed.
        Assert.DoesNotContain("was declined", text, StringComparison.Ordinal);
    }

    // The v3 zip is downloaded, extracted and then run elevated. A ref that
    // can move - a branch head, a tag - means whoever moves it next decides
    // what runs as administrator on every machine that clicks the radio. Only
    // a 40-hex commit id names bytes that cannot change under us.
    [Fact]
    public void V3Package_IsAddressedByAnImmutableCommit_NotAMovableRef()
    {
        var url = DriverPackageCatalog.V3ZipUrl;

        Assert.Matches(@"^https://github\.com/LesleyMurfin/magic-mouse-v3-windows-fix/archive/[0-9a-f]{40}\.zip$", url);
        Assert.Matches("^[0-9a-f]{40}$", DriverPackageCatalog.V3RepoCommit);
        Assert.NotEqual(new string('0', 40), DriverPackageCatalog.V3RepoCommit);

        // Neither of GitHub's movable archive shapes: refs/heads/<branch> is a
        // branch head, refs/tags/<tag> is a tag that can be force-moved.
        Assert.DoesNotContain("refs/heads", url, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("refs/tags", url, StringComparison.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("main")]
    [InlineData("master")]
    [InlineData("HEAD")]
    [InlineData("develop")]
    public void V3Package_ArchiveUrl_NamesNoBranch(string movableRef)
    {
        var url = DriverPackageCatalog.V3ZipUrl;

        Assert.DoesNotContain($"/{movableRef}.zip", url, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain($"/heads/{movableRef}", url, StringComparison.OrdinalIgnoreCase);
        Assert.NotEqual(DriverPackageCatalog.V3RepoCommit, movableRef, StringComparer.OrdinalIgnoreCase);
    }

    // A pinned commit says which bytes were meant. It does not say the bytes
    // that arrived are those bytes: a TLS-terminating proxy or a tampered
    // mirror answers any URL. The catalogue therefore also carries the
    // known-good SHA-256 the installer checks before it extracts anything.
    [Fact]
    public void V3Package_CarriesAKnownGoodSha256_ForTheBytesItWillExecute()
    {
        Assert.Matches("^[0-9a-f]{64}$", DriverPackageCatalog.V3ZipSha256);

        // Not a placeholder: all-zero, and the digest of zero bytes, are the
        // two values that would wave an empty or stubbed download through.
        Assert.NotEqual(new string('0', 64), DriverPackageCatalog.V3ZipSha256);
        Assert.NotEqual(
            "e3b0c44298fc1c149afbf4c8996fb92427ae41e4649b934ca495991b7852b855",
            DriverPackageCatalog.V3ZipSha256);
    }

    // The commit and the digest have to move together or the genuine package
    // is refused on every installed copy. The job that downloads the archive
    // and compares it (`Driver pin`) is advisory - it filters by path, so it
    // cannot be a required check. driver-pin.lock is a second written record
    // of the pair, and this test is what makes it binding: it runs in
    // `Build and test`, which is required. What that stops is a half edit -
    // one of the two files moved, the other not. It is not a digest check: a
    // commit bumped in both the catalogue and the lock, with the stale digest
    // left in both, passes here and is caught only by the advisory download.
    [Fact]
    public void V3Package_Pin_MatchesTheCommittedLock()
    {
        var lockFile = ReadPinLock();

        Assert.Equal(DriverPackageCatalog.V3RepoCommit, lockFile["commit"]);
        Assert.Equal(DriverPackageCatalog.V3ZipSha256, lockFile["sha256"]);
    }

    // driver-pin.lock is embedded in this assembly rather than read off disk:
    // the test runs from bin/, the lock lives at the repository root, and
    // walking up for it would make the test depend on the layout of the
    // output directory.
    private static Dictionary<string, string> ReadPinLock()
    {
        using var stream = typeof(DriverPackageCatalogTests).Assembly
            .GetManifestResourceStream("driver-pin.lock");
        Assert.NotNull(stream);

        using var reader = new StreamReader(stream!);
        var pairs = new Dictionary<string, string>(StringComparer.Ordinal);
        string? line;
        while ((line = reader.ReadLine()) is not null)
        {
            var text = line.Trim();
            if (text.Length == 0 || text.StartsWith('#'))
            {
                continue;
            }

            var parts = text.Split(' ', 2, StringSplitOptions.TrimEntries);
            Assert.Equal(2, parts.Length);
            pairs[parts[0]] = parts[1];
        }

        // A lock that lost a line must fail loudly, not pass vacuously.
        Assert.Equal(new[] { "commit", "sha256" }, pairs.Keys.OrderBy(k => k, StringComparer.Ordinal));
        return pairs;
    }
}

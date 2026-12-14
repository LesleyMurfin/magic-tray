// SPDX-License-Identifier: MIT
using MagicMouseTray;
using System.Reflection;
using System.Text.RegularExpressions;
using Xunit;

namespace MagicMouseTray.Tests;

public class DiagnosticScriptsTests
{
    // The names the menu is built from. Nothing in production reads them as a
    // list - TrayApp.BuildMenu resolves each constant by name - so the list
    // lives here, with its only consumers.
    private static readonly string[] MenuScriptNames =
    [
        DiagnosticScripts.CaptureState,
        DiagnosticScripts.DiagnoseDriver,
        DiagnosticScripts.DiagnoseAndRecover,
        DiagnosticScripts.BtStackSnapshot,
        DiagnosticScripts.HidReport,
    ];

    [Fact]
    public void Find_CaptureState_FromNestedBin_WalksUpToScripts()
    {
        using var tree = FakeTree.Create();
        var cap = tree.WriteScripts("capture-state.ps1");
        tree.WriteScripts("mm-state-flip.ps1");
        tree.WriteScripts("mm-rev-eng.ps1");

        Assert.Equal(cap, DiagnosticScripts.Find(DiagnosticScripts.CaptureState, tree.Start));
        Assert.Equal(cap, DiagnosticScripts.Find("capture-state.ps1", tree.Start));
    }

    [Fact]
    public void Find_DiagnoseDriver_AtRepoRoot_FromNestedStart()
    {
        using var tree = FakeTree.Create();
        var diag = tree.WriteRoot("diagnose-driver.ps1");

        Assert.Equal(diag, DiagnosticScripts.Find(DiagnosticScripts.DiagnoseDriver, tree.Start));
    }

    [Fact]
    public void Find_HidReport_FromNestedBin_WalksUpToScripts()
    {
        using var tree = FakeTree.Create();
        var hid = tree.WriteScripts("mm-hid-report.ps1");

        Assert.Equal(hid, DiagnosticScripts.Find(DiagnosticScripts.HidReport, tree.Start));
        Assert.Equal(hid, DiagnosticScripts.Find("mm-hid-report.ps1", tree.Start));
    }

    [Fact]
    public void Find_CaptureState_NextToStart_WithoutScriptsFolder()
    {
        using var tree = FakeTree.Create(createScripts: false);
        var cap = Path.Combine(tree.Start, "capture-state.ps1");
        File.WriteAllText(cap, "# next to exe");

        Assert.Equal(cap, DiagnosticScripts.Find(DiagnosticScripts.CaptureState, tree.Start));
    }

    [Fact]
    public void FindStackDump_IsTheSnapshotSlot_NothingElseFillsIt()
    {
        using var tree = FakeTree.Create();
        var snap = tree.WriteScripts("mm-bt-stack-snapshot.ps1");
        tree.WriteScripts("mm-devmgr-dump.ps1");

        var found = DiagnosticScripts.FindStackDump(tree.Start);
        Assert.NotNull(found);
        Assert.Equal(DiagnosticScripts.BtStackSnapshotLabel, found.Value.Label);
        Assert.Equal(snap, found.Value.Path);
    }

    // mm-devmgr-dump.ps1 is in no commit of this repo and in no published
    // package, so a file of that name next to the exe is not something Magic
    // Tray shipped and the menu must not offer to run it. The stack-dump slot
    // is the snapshot or it is empty.
    [Fact]
    public void FindStackDump_WithoutTheSnapshot_OffersNothing()
    {
        using var tree = FakeTree.Create();
        tree.WriteScripts("mm-devmgr-dump.ps1");

        Assert.Null(DiagnosticScripts.FindStackDump(tree.Start));
    }

    [Fact]
    public void Find_MissingName_IsNull()
    {
        using var tree = FakeTree.Create();
        Assert.Null(DiagnosticScripts.Find("capture-state.ps1", tree.Start));
        Assert.Null(DiagnosticScripts.Find("missing.ps1", tree.Start));
        Assert.Null(DiagnosticScripts.FindStackDump(tree.Start));
    }

    // What the walk returns is run elevated, so an ancestor only counts when it
    // is the checkout the exe was built in. A user who copied the exe alone out
    // of a release leaves ancestors like Downloads, the profile and C:\ - all
    // writable without elevation - and a scripts\ folder planted in one of them
    // must never be found.
    [Fact]
    public void Find_IgnoresAScriptsFolderInAnAncestorThatIsNotTheCheckout()
    {
        using var tree = FakeTree.Create(sourceCheckout: false);
        tree.WriteScripts("capture-state.ps1");
        tree.WriteRoot("diagnose-driver.ps1");

        Assert.Null(DiagnosticScripts.Find(DiagnosticScripts.CaptureState, tree.Start));
        Assert.Null(DiagnosticScripts.Find(DiagnosticScripts.DiagnoseDriver, tree.Start));
    }

    [Fact]
    public void Allowlist_IsExistingScripts_NotDumpOrSkippedLabs()
    {
        Assert.Equal(
            new[]
            {
                "capture-state.ps1",
                "diagnose-driver.ps1",
                "diagnose-and-recover.ps1",
                "mm-bt-stack-snapshot.ps1",
                "mm-hid-report.ps1",
            },
            MenuScriptNames);

        foreach (var name in MenuScriptNames)
        {
            Assert.DoesNotContain("mm-rev-eng", name, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("mm-magicutilities-capture", name, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("mm-state-flip", name, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("etw", name, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("driver-state", name, StringComparison.OrdinalIgnoreCase);
            Assert.DoesNotContain("PATH-A", name, StringComparison.OrdinalIgnoreCase);
        }
    }

    // Every name the menu is built from is a literal const on DiagnosticScripts,
    // so this check covers the registry whole: a name or a label that spells
    // out a .ps1 the package does not carry is dead registration, not a feature.
    [Fact]
    public void Registry_DeclaresNoScriptTheRepoDoesNotShip()
    {
        var declared = typeof(DiagnosticScripts)
            .GetFields(BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic)
            .Where(f => f.IsLiteral && f.FieldType == typeof(string))
            .Select(f => (Field: f.Name, Value: (string)f.GetRawConstantValue()!))
            .ToList();
        Assert.NotEmpty(declared);

        foreach (var (field, value) in declared)
        {
            var script = Regex.Match(value, @"[A-Za-z0-9._-]+\.ps1");
            if (!script.Success)
                continue;
            Assert.True(
                RepoTree.ScriptExists(script.Value),
                $"DiagnosticScripts.{field} = \"{value}\", but {script.Value} is not in this repo.");
        }
    }

    [Fact]
    public void StartInfo_IsPowershellFile_NotDumpFormat()
    {
        var path = @"C:\repo\scripts\capture-state.ps1";
        var psi = DiagnosticScripts.StartInfo(path);
        Assert.Equal("powershell.exe", psi.FileName);
        Assert.Contains("-NoProfile", psi.Arguments, StringComparison.Ordinal);
        Assert.Contains("-ExecutionPolicy Bypass", psi.Arguments, StringComparison.Ordinal);
        Assert.Contains("-NoExit", psi.Arguments, StringComparison.Ordinal);
        Assert.Contains("-File", psi.Arguments, StringComparison.Ordinal);
        Assert.Contains("capture-state.ps1", psi.Arguments, StringComparison.Ordinal);
        Assert.Equal("-NoProfile -ExecutionPolicy Bypass -NoExit -File \"C:\\repo\\scripts\\capture-state.ps1\"", psi.Arguments);
        Assert.DoesNotContain("driver-state.txt", psi.Arguments, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Format", psi.Arguments, StringComparison.Ordinal);
        Assert.True(psi.UseShellExecute);
    }

    [Fact]
    public void Labels_AreScriptNames_NoPathA()
    {
        Assert.Equal("Run capture-state.ps1", DiagnosticScripts.CaptureStateLabel);
        Assert.Equal("Run diagnose-driver.ps1", DiagnosticScripts.DiagnoseDriverLabel);
        Assert.Equal("Run diagnose-and-recover.ps1", DiagnosticScripts.DiagnoseAndRecoverLabel);
        Assert.Equal("Run mm-bt-stack-snapshot.ps1", DiagnosticScripts.BtStackSnapshotLabel);
        Assert.Equal("Run mm-hid-report.ps1", DiagnosticScripts.HidReportLabel);

        Assert.DoesNotContain("PATH-A", DiagnosticScripts.CaptureStateLabel, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("PATH-A", DiagnosticScripts.DiagnoseDriverLabel, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("PATH-A", DiagnosticScripts.DiagnoseAndRecoverLabel, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("PATH-A", DiagnosticScripts.BtStackSnapshotLabel, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("PATH-A", DiagnosticScripts.HidReportLabel, StringComparison.OrdinalIgnoreCase);
        Assert.DoesNotContain("Show driver state", DiagnosticScripts.CaptureStateLabel, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public void Find_RejectsPathTraversal()
    {
        using var tree = FakeTree.Create();
        tree.WriteScripts("capture-state.ps1");
        Assert.Null(DiagnosticScripts.Find(@"..\capture-state.ps1", tree.Start));
        Assert.Null(DiagnosticScripts.Find("scripts/capture-state.ps1", tree.Start));
        Assert.Null(DiagnosticScripts.Find("", tree.Start));
    }

    sealed class FakeTree : IDisposable
    {
        public string Root { get; }
        public string Start { get; }
        readonly string _scripts;

        FakeTree(string root, string start, string scripts)
        {
            Root = root;
            Start = start;
            _scripts = scripts;
        }

        // sourceCheckout writes the csproj the resolvers look for before they
        // trust an ancestor; a real `dotnet run` tree always has it, and only
        // the planted-script case above is built without it.
        public static FakeTree Create(bool createScripts = true, bool sourceCheckout = true)
        {
            var root = Path.Combine(Path.GetTempPath(), "mm-diag-" + Guid.NewGuid().ToString("N"));
            var start = Path.Combine(root, "MagicMouseTray", "bin", "Release", "net8", "win-x64");
            var scripts = Path.Combine(root, "scripts");
            Directory.CreateDirectory(start);
            if (createScripts)
                Directory.CreateDirectory(scripts);
            if (sourceCheckout)
            {
                File.WriteAllText(
                    Path.Combine(root, "MagicMouseTray", "MagicMouseTray.csproj"), "<Project />");
            }
            return new FakeTree(root, start, scripts);
        }

        public string WriteScripts(string name)
        {
            Directory.CreateDirectory(_scripts);
            var path = Path.Combine(_scripts, name);
            File.WriteAllText(path, "# " + name);
            return path;
        }

        public string WriteRoot(string name)
        {
            var path = Path.Combine(Root, name);
            File.WriteAllText(path, "# " + name);
            return path;
        }

        public void Dispose()
        {
            try { Directory.Delete(Root, recursive: true); }
            catch { }
        }
    }
}

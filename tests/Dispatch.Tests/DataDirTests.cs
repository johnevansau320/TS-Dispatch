using Dispatch.Core.Settings;

namespace Dispatch.Tests;

public class DataDirTests
{
    static string NewRoot()
    {
        var r = Path.Combine(Path.GetTempPath(), "dd-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(r);
        return r;
    }

    [Fact]
    public void FreshPc_UsesNewName()
    {
        var root = NewRoot();
        try { Assert.Equal(Path.Combine(root, "TS-Dispatch"), AppSettings.ResolveDir(root)); }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void OldFolder_IsMovedToNewName()
    {
        var root = NewRoot();
        try
        {
            var old = Path.Combine(root, "ETS2-ATS-Dispatch");
            Directory.CreateDirectory(Path.Combine(old, "models"));
            File.WriteAllText(Path.Combine(old, "settings.json"), "{\"DriverName\":\"Kim\"}");

            var dir = AppSettings.ResolveDir(root);

            Assert.Equal(Path.Combine(root, "TS-Dispatch"), dir);
            Assert.Equal("{\"DriverName\":\"Kim\"}", File.ReadAllText(Path.Combine(dir, "settings.json")));
            Assert.True(Directory.Exists(Path.Combine(dir, "models")));
            Assert.False(Directory.Exists(old));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void BothFolders_NewWinsAndOldIsLeftAlone()
    {
        var root = NewRoot();
        try
        {
            var old = Path.Combine(root, "ETS2-ATS-Dispatch");
            var now = Path.Combine(root, "TS-Dispatch");
            Directory.CreateDirectory(old); Directory.CreateDirectory(now);
            File.WriteAllText(Path.Combine(old, "settings.json"), "old");

            Assert.Equal(now, AppSettings.ResolveDir(root));
            Assert.True(File.Exists(Path.Combine(old, "settings.json")));
        }
        finally { Directory.Delete(root, true); }
    }

    [Fact]
    public void OldFolderInUse_KeepsUsingIt()
    {
        var root = NewRoot();
        var old = Path.Combine(root, "ETS2-ATS-Dispatch");
        Directory.CreateDirectory(old);
        var file = Path.Combine(old, "radio.jsonl");
        try
        {
            using (new FileStream(file, FileMode.Create, FileAccess.ReadWrite, FileShare.None))
                Assert.Equal(old, AppSettings.ResolveDir(root));
        }
        finally { Directory.Delete(root, true); }
    }
}

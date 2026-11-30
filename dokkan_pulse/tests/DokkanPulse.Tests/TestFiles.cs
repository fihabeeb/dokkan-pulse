using DokkanPulse.Core;

namespace DokkanPulse.Tests;

/// <summary>
/// Temp folders for tests, and the ONLY way tests get at "mine 2.sqlite":
/// as a fresh copy inside a temp folder. The real file is never opened by tests.
/// </summary>
public sealed class TempFolder : IDisposable
{
    public TempFolder()
    {
        Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "DokkanPulseTests", Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(Path);
    }

    public string Path { get; }

    public string Combine(params string[] parts) => System.IO.Path.Combine([Path, .. parts]);

    public void Dispose()
    {
        try { Directory.Delete(Path, recursive: true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}

public static class TestFiles
{
    /// <summary>The real "Dokkan Pulse" folder (found by walking up from the test bin folder).</summary>
    public static AppPaths RealPaths { get; } = AppPaths.Discover();

    /// <summary>The real codes folder. Only for reading; tests that edit codes use <see cref="CopyOfCodesFolder"/>.</summary>
    public static string RealCodesFolder => RealPaths.DefaultCodesFolder;

    /// <summary>Copies the real codes\*.txt files into <paramref name="folder"/>\codes and returns that path.</summary>
    public static string CopyOfCodesFolder(TempFolder folder)
    {
        var copy = folder.Combine("codes");
        Directory.CreateDirectory(copy);
        foreach (var file in Directory.GetFiles(RealCodesFolder, "*.txt"))
            File.Copy(file, Path.Combine(copy, Path.GetFileName(file)));
        return copy;
    }

    /// <summary>
    /// Copies the real patches DB into <paramref name="folder"/> and returns the copy's path.
    /// Tests must use this and never <see cref="AppPaths.DefaultPatchDb"/> directly.
    /// </summary>
    public static string CopyOfPatchDb(TempFolder folder)
    {
        var source = RealPaths.DefaultPatchDb;
        if (!File.Exists(source))
            throw new FileNotFoundException("Real patches DB not found to copy.", source);

        var copy = folder.Combine("patches_copy.sqlite");
        File.Copy(source, copy);

        if (string.Equals(Path.GetFullPath(copy), Path.GetFullPath(source), StringComparison.OrdinalIgnoreCase))
            throw new InvalidOperationException("Refusing to hand out the real patches DB to a test.");

        return copy;
    }
}

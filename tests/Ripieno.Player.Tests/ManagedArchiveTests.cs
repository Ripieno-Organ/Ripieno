using System.Security.Cryptography;
using Ripieno.Player.Engine.Loading.Import;

namespace Ripieno.Player.Tests;

/// <summary>
/// The archives of «Carica nuovo organo» read by SharpCompress (Linux/macOS, or Windows without 7z.dll; 20 Nov 2026):
/// every file, every volume, the same bytes 7z.dll gives. Archives in Data\Archives (SOURCES.md says where from).
/// </summary>
public class ManagedArchiveTests
{
    private static string Archive(string name) => Path.Combine(AppContext.BaseDirectory, "Data", "Archives", name);

    public static TheoryData<string, int> Archives => new()
    {
        { "Rar5.rar", 0 },
        { "Rar5.solid.rar", 0 },
        { "Rar5.multi.part01.rar", 5 },
        { "Rar.multi.solid.part01.rar", 5 },
        { "Rar2.multi.rar", 6 },
        { "Test.solid.7z", 0 },
        { "Test.nonsolid.7z", 0 },
        { "Test.split.7z.001", 0 },
    };

    private static Dictionary<string, byte[]> ReadAll(IArchiveReader archive)
    {
        var files = new Dictionary<string, byte[]>(StringComparer.Ordinal);
        var errors = archive.Extract(archive.Entries.ToList(), (e, bytes, ok) =>
        {
            Assert.True(ok, e.Path);
            files[e.Path.Replace('\\', '/')] = bytes!;
        }, null, CancellationToken.None);
        Assert.Empty(errors);
        return files;
    }

    [Theory]
    [MemberData(nameof(Archives))]
    public void EveryFileIsReadWhole(string name, int laterVolumes)
    {
        using var archive = ManagedArchive.Open(Archive(name));
        Assert.NotNull(archive);
        Assert.NotEmpty(archive.Entries);
        Assert.Equal(laterVolumes, archive.Volumes.Count);
        var files = ReadAll(archive);
        Assert.Equal(archive.Entries.Count, files.Count);
        foreach (var e in archive.Entries) Assert.Equal(e.Size, files[e.Path.Replace('\\', '/')].LongLength);
    }

    [Theory]
    [MemberData(nameof(Archives))]
    public void SameFilesAndBytesAs7zDll(string name, int laterVolumes)
    {
        _ = laterVolumes;
        if (!SevenZip.Available) return;   // Linux/macOS: no 7z.dll to compare with
        using var managed = ManagedArchive.Open(Archive(name))!;
        using var native = SevenZip.Open(Archive(name))!;
        var a = ReadAll(managed);
        var b = ReadAll(native);
        Assert.Equal(b.Keys.Order(), a.Keys.Order());
        foreach (var (path, bytes) in b) Assert.True(bytes.AsSpan().SequenceEqual(a[path]), path);
    }

    [Fact]
    public void SevenZipFilesHoldWhatWasPacked()
    {
        var hashes = new List<string>();
        foreach (var name in new[] { "Test.solid.7z", "Test.nonsolid.7z", "Test.split.7z.001" })
        {
            using var archive = ManagedArchive.Open(Archive(name))!;
            var files = ReadAll(archive);
            var sharp = files.Single(f => f.Key.EndsWith("037-C#.wav", StringComparison.Ordinal)).Value;
            Assert.Equal(90000, sharp.Length);
            for (int i = 0; i < sharp.Length; i++) Assert.Equal((byte)(i * 7 % 251), sharp[i]);
            hashes.Add(string.Join(",", files.OrderBy(f => f.Key, StringComparer.Ordinal).Select(f => Convert.ToHexString(SHA256.HashData(f.Value)))));
        }
        Assert.Single(hashes.Distinct());
    }

    [Fact]
    public void OnlyTheFilesAskedForAreHandedOver()
    {
        using var archive = ManagedArchive.Open(Archive("Rar5.solid.rar"))!;
        var wanted = archive.Entries.Where((_, i) => i % 2 == 1).ToList();
        var got = new List<string>();
        Assert.Empty(archive.Extract(wanted, (e, _, ok) => { Assert.True(ok); got.Add(e.Path); }, null, CancellationToken.None));
        Assert.Equal(wanted.Select(e => e.Path), got);
    }

    [Fact]
    public void FileCanGoToAStreamInsteadOfMemory()
    {
        using var archive = ManagedArchive.Open(Archive("Test.solid.7z"))!;
        var entry = archive.Entries.MaxBy(e => e.Size)!;
        var into = new MemoryStream();
        byte[]? handed = [1];
        var errors = archive.Extract([entry], (_, bytes, ok) => { Assert.True(ok); handed = bytes; }, _ => new KeepOpen(into), CancellationToken.None);
        Assert.Empty(errors);
        Assert.Null(handed);
        Assert.Equal(entry.Size, into.Length);
    }

    [Fact]
    public void PasswordIsRefusedWithAClearMessage()
    {
        Assert.Throws<InvalidDataException>(() => ManagedArchive.Open(Archive("Rar5.encrypted_filesOnly.rar"))?.Dispose());
    }

    [Fact]
    public void NotAnArchiveIsNull()
    {
        Assert.Null(ManagedArchive.Open(Archive("SOURCES.md")));
    }

    [Fact]
    public void CancelStopsTheExtraction()
    {
        using var archive = ManagedArchive.Open(Archive("Test.solid.7z"))!;
        using var cancel = new CancellationTokenSource();
        cancel.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => archive.Extract(archive.Entries.ToList(), (_, _, _) => { }, null, cancel.Token));
    }

    /// <summary>The extraction closes the stream it was given: this one stays readable for the test.</summary>
    private sealed class KeepOpen(MemoryStream inner) : MemoryStream
    {
        public override void Write(byte[] buffer, int offset, int count) => inner.Write(buffer, offset, count);
        public override void Write(ReadOnlySpan<byte> buffer) => inner.Write(buffer);
    }
}

// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using Cpm.Core.Jobs;
using Cpm.Core.Localization;

namespace Cpm.Core.Archive;

public sealed record VerifyResult(bool Ok, IReadOnlyList<string> Damaged);

/// <summary>
/// Opens a .cpm backup. Every entry name is checked first (no rooted names, no "..", only profiles/ and shared/ besides
/// manifest.json and README.txt), so a crafted archive can never write outside its target. A newer major format is
/// refused. Verify re-reads every file and names the ones whose SHA-256 does not match.
/// </summary>
public sealed class ArchiveReader : IDisposable
{
    private readonly Stream _stream;
    private readonly Stream? _decrypted;
    private readonly ZipArchive _zip;

    private ArchiveReader(Stream stream, Stream? decrypted, ZipArchive zip, Manifest manifest)
    {
        _stream = stream;
        _decrypted = decrypted;
        _zip = zip;
        Manifest = manifest;
    }

    /// <summary>True when the backup at this path is password-protected.</summary>
    public static bool IsEncrypted(string path)
    {
        using var fs = File.OpenRead(path);
        return CpmCrypto.IsEncrypted(fs);
    }

    /// <summary>The hint typed when the backup was protected, or null.</summary>
    public static string? ReadHint(string path)
    {
        using var fs = File.OpenRead(path);
        return CpmCrypto.ReadHint(fs);
    }

    /// <summary>True for an error from reading the file (a drive or the network), not from its content: a cut-short
    /// file (end of stream) or bad data is the content's fault.</summary>
    public static bool IsReadFailure(Exception e)
    {
        if (e is UnauthorizedAccessException || (e is IOException && e is not EndOfStreamException)) return true;
        // The zip reader wraps a read failure in "the directory is corrupt": a drive, network, sharing or cloud-provider
        // error underneath is the cause that counts. Other errors there (a seek before the start of a cut-short file,
        // "the parameter is incorrect") are damage.
        for (var x = e.InnerException; x != null; x = x.InnerException)
            if (x is UnauthorizedAccessException || (x is IOException && x is not EndOfStreamException && IsDeviceError(x.HResult)))
                return true;
        return false;
    }

    // Windows errors of a drive, a network share, another program holding the file, or a cloud provider.
    private static bool IsDeviceError(int hresult)
    {
        if ((hresult & unchecked((int)0xFFFF0000)) != unchecked((int)0x80070000)) return false;
        var code = hresult & 0xFFFF;
        return code is 2 or 3 or 15 or 21 or 23 or 30 or 31 or 32 or 33 or 53 or 55 or 59 or 64 or 67 or 121 or 1117 or 1167 or 1231
            || code is >= 358 and <= 406;   // ERROR_CLOUD_FILE_*
    }

    // Every value the app reads from the manifest later (list, check, restore) is there.
    private static bool Complete(Manifest m) =>
        m.BackupId is not null && m.App is not null && m.Profiles is not null && m.Projects is not null && m.Sessions is not null && m.Files is not null
        && m.Excluded is not null && m.Skipped is not null && m.Warnings is not null
        && m.Profiles.All(x => x is { Id: not null, DisplayName: not null, Roots: not null })
        && m.Files.All(x => x is { Path: not null, Root: not null, Rel: not null, Sha256: not null })
        && m.Projects.All(x => x is { Profile: not null, Cwd: not null, Folder: not null })
        && m.Sessions.All(x => x is { Profile: not null, Kind: not null, Id: not null })
        && m.Excluded.All(x => x is { Rule: not null }) && m.Skipped.All(x => x is { Rel: not null })
        && m.Warnings.All(x => x is not null);

    public Manifest Manifest { get; }

    public static ArchiveReader Open(string path, string? password)
    {
        var fs = File.OpenRead(path);
        Stream? decrypted = null;
        try
        {
            if (CpmCrypto.IsEncrypted(fs))
            {
                if (password == null) throw new WrongPasswordException(L.T("This backup is protected with a password. Enter its password to open it."));
                decrypted = CpmCrypto.DecryptFrom(fs, password);
            }
            ZipArchive zip;
            try { zip = new ZipArchive(decrypted ?? fs, ZipArchiveMode.Read, leaveOpen: true, entryNameEncoding: Encoding.UTF8); }
            catch (InvalidDataException e) { throw new DamagedArchiveException(L.T("This file is not a backup made by this app, or it is damaged."), e); }
            try
            {
                foreach (var e in zip.Entries) CheckName(e.FullName);
                var entry = zip.GetEntry("manifest.json") ?? throw new DamagedArchiveException(L.T("The backup has no manifest.json. It is damaged or not made by this app."));
                Manifest manifest;
                try
                {
                    using var s = entry.Open();
                    manifest = JsonSerializer.Deserialize<Manifest>(s, Manifest.Json) ?? throw new JsonException("empty");
                }
                catch (Exception e) when (e is JsonException or InvalidDataException or NotSupportedException)
                {
                    throw new DamagedArchiveException(L.T("The backup's manifest.json cannot be read. The backup is damaged."), e);
                }
                if (manifest.Format != "cpm") throw new DamagedArchiveException(L.T("This file is not a backup made by this app."));
                // The format version first: a newer one is "newer", whatever else it holds.
                if (manifest.FormatVersion == null) throw new DamagedArchiveException(L.T("The backup's format version cannot be read. The backup is damaged."));
                if (manifest.Major > 1) throw new UnsupportedFormatException(L.T("This backup was made by a newer version of the app. Update the app to open this backup."));
                // JSON can set any list or text to null: such a manifest is damaged, not a crash later.
                if (!Complete(manifest)) throw new DamagedArchiveException(L.T("The backup's manifest.json is incomplete. The backup is damaged."));
                if (manifest.Major < 1) throw new DamagedArchiveException(L.T("The backup's format version cannot be read. The backup is damaged."));
                return new ArchiveReader(fs, decrypted, zip, manifest);
            }
            catch (InvalidDataException e)
            {
                // The zip directory is read lazily, on the first look at the entries: its damage shows up here.
                zip.Dispose();
                throw new DamagedArchiveException(L.T("This file is not a backup made by this app, or it is damaged."), e);
            }
            catch
            {
                zip.Dispose();
                throw;
            }
        }
        catch
        {
            decrypted?.Dispose();
            fs.Dispose();
            throw;
        }
    }

    /// <summary>Refuses an entry name that could reach outside the backup's own folders.</summary>
    public static void CheckName(string name)
    {
        if (name is "manifest.json" or "README.txt") return;
        var bad = name.Length == 0 || name.Contains('\\') || name.Contains(':') || name.StartsWith('/') || Path.IsPathRooted(name)
                  || name.Split('/').Any(seg => seg is ".." or "." || seg.Length == 0 && !name.EndsWith('/'))
                  || !(name.StartsWith("profiles/", StringComparison.Ordinal) || name.StartsWith("shared/", StringComparison.Ordinal));
        if (bad) throw new DamagedArchiveException(L.F("The backup holds an unsafe file name ({0}). It is damaged or was made to cause harm, so it is not opened.", name));
    }

    public Stream OpenEntry(string entryPath)
    {
        CheckName(entryPath);
        var e = _zip.GetEntry(entryPath) ?? throw new DamagedArchiveException(L.F("The backup is missing {0}.", entryPath));
        return e.Open();
    }

    public bool HasEntry(string entryPath) => _zip.GetEntry(entryPath) != null;

    public VerifyResult Verify(CancelFlag c, IProgressSink p)
    {
        var damaged = new List<string>();
        var done = 0;
        foreach (var f in Manifest.Files)
        {
            c.ThrowIfSet();
            var e = _zip.GetEntry(f.Path);
            if (e == null) { damaged.Add(f.Path); continue; }
            try
            {
                using var s = e.Open();
                var hash = Convert.ToHexString(SHA256.HashData(s)).ToLowerInvariant();
                if (hash != f.Sha256) damaged.Add(f.Path);
            }
            // A read failure (a drive or the network) is not damage: it stops the check, which says so.
            catch (Exception ex) when ((ex is InvalidDataException or IOException or DamagedArchiveException) && !IsReadFailure(ex)) { damaged.Add(f.Path); }
            p.Report(new JobProgress(L.T("Checking the backup"), ++done, Manifest.Files.Count, f.Rel));
        }
        return new VerifyResult(damaged.Count == 0, damaged);
    }

    public void Dispose()
    {
        _zip.Dispose();
        _decrypted?.Dispose();
        _stream.Dispose();
    }
}

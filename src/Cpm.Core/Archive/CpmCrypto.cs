// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Buffers.Binary;
using System.Security.Cryptography;
using System.Text.Json;
using Cpm.Core.Localization;

namespace Cpm.Core.Archive;

/// <summary>
/// Password protection for .cpm backups (SPEC §10). The file is the magic "CPMENC1\0", a 4-byte header length, the
/// header JSON {kdf, iterations, salt, chunkSize, noncePrefix, keyCheck}, then the zip in AES-256-GCM chunks of 1 MiB,
/// each followed by its 16-byte tag. Keys: master = PBKDF2-SHA256(NFC password, salt, 600,000); encKey =
/// HMAC-SHA256(master, "cpm-enc-v1"); keyCheck = HMAC-SHA256(master, "cpm-check-v1")[0..16]. A chunk's nonce is the
/// 7-byte prefix, its 4-byte big-endian number and a last-chunk flag, so a changed, missing, added or moved chunk
/// fails its tag. The SHA-256 of the header bytes is every chunk's associated data. The header holds no names.
/// </summary>
public static class CpmCrypto
{
    public const int DefaultIterations = 600_000;
    public const int ChunkSize = 1 << 20;
    public const int TagSize = 16;
    internal const int SaltSize = 16, PrefixSize = 7, CheckSize = 16, NonceSize = 12;
    internal const int MinIterations = 1_000, MaxIterations = 10_000_000;
    internal const int MinChunk = 4096, MaxChunk = 64 << 20, MaxHeader = 64 * 1024;
    private const string Kdf = "pbkdf2-sha256";

    public static ReadOnlySpan<byte> Magic => "CPMENC1\0"u8;

    /// <summary>A write-only stream that encrypts into <paramref name="output"/>; the header is written at once. Disposing
    /// it writes the last chunk; the output itself stays open.</summary>
    public static Stream EncryptTo(Stream output, string password) => EncryptTo(output, password, DefaultIterations);

    /// <summary>As above, with the hint the user typed kept in the header (unencrypted, so anyone can read it).</summary>
    public static Stream EncryptTo(Stream output, string password, string? hint) => EncryptTo(output, password, DefaultIterations, hint);

    /// <summary>Tests only: fewer key-derivation rounds, so they run quickly. The app always uses 600,000.</summary>
    internal static Stream EncryptTo(Stream output, string password, int iterations, string? hint = null)
    {
        var salt = RandomNumberGenerator.GetBytes(SaltSize);
        var prefix = RandomNumberGenerator.GetBytes(PrefixSize);
        var (key, check) = Keys(password, salt, iterations);
        using var ms = new MemoryStream();
        using (var w = new Utf8JsonWriter(ms))
        {
            w.WriteStartObject();
            w.WriteString("kdf", Kdf);
            w.WriteNumber("iterations", iterations);
            w.WriteBase64String("salt", salt);
            w.WriteNumber("chunkSize", ChunkSize);
            w.WriteBase64String("noncePrefix", prefix);
            w.WriteBase64String("keyCheck", check);
            if (!string.IsNullOrWhiteSpace(hint)) w.WriteString("hint", hint.Trim());
            w.WriteEndObject();
        }
        var header = ms.ToArray();
        Span<byte> length = stackalloc byte[4];
        BinaryPrimitives.WriteInt32LittleEndian(length, header.Length);
        output.Write(Magic);
        output.Write(length);
        output.Write(header);
        return new EncryptingStream(output, key, prefix, SHA256.HashData(header), ChunkSize);
    }

    /// <summary>A seekable, read-only stream of the plain zip. Throws WrongPasswordException when the key check fails
    /// (a wrong password, or a damaged salt, iteration count or key check, which look the same), DamagedArchiveException
    /// for any other damage to the header or to the last chunk (a cut-off file), and UnsupportedFormatException for a
    /// key-derivation method this version does not know. Other damaged chunks are reported when they are read.</summary>
    public static Stream DecryptFrom(Stream input, string password)
    {
        if (!input.CanSeek || !input.CanRead) throw new ArgumentException("The backup must be read from a seekable stream.", nameof(input));
        input.Position = 0;
        Span<byte> start = stackalloc byte[12];
        if (input.ReadAtLeast(start, 12, throwOnEndOfStream: false) < 12 || !start[..8].SequenceEqual(Magic))
            throw new DamagedArchiveException(L.T("This file is not a password-protected backup, or its start is damaged."));
        var length = BinaryPrimitives.ReadInt32LittleEndian(start[8..]);
        if (length is <= 0 or > MaxHeader) throw new DamagedArchiveException(L.T("The backup's header is damaged."));
        var header = new byte[length];
        if (input.ReadAtLeast(header, length, throwOnEndOfStream: false) < length) throw new DamagedArchiveException(L.T("The backup's header is damaged."));

        string? kdf = null;
        int iterations = 0, chunk = 0;
        byte[]? salt = null, prefix = null, keyCheck = null;
        try
        {
            using var doc = JsonDocument.Parse(header);
            foreach (var p in doc.RootElement.EnumerateObject())
                switch (p.Name)
                {
                    case "kdf": kdf = p.Value.GetString(); break;
                    case "iterations": iterations = p.Value.GetInt32(); break;
                    case "salt": salt = p.Value.GetBytesFromBase64(); break;
                    case "chunkSize": chunk = p.Value.GetInt32(); break;
                    case "noncePrefix": prefix = p.Value.GetBytesFromBase64(); break;
                    case "keyCheck": keyCheck = p.Value.GetBytesFromBase64(); break;
                }
        }
        catch (Exception e) when (e is JsonException or FormatException or InvalidOperationException)
        {
            throw new DamagedArchiveException(L.T("The backup's header is damaged."), e);
        }
        // A missing kdf (or a damaged field name) is damage; a well-formed name this version does not know is a newer format.
        if (kdf == null) throw new DamagedArchiveException(L.T("The backup's header is damaged."));
        if (kdf != Kdf) throw new UnsupportedFormatException(L.T("This backup uses a kind of password protection this version does not know. Update the app to open it."));
        if (iterations is < MinIterations or > MaxIterations || chunk is < MinChunk or > MaxChunk
            || salt is not { Length: >= SaltSize and <= 64 } || prefix is not { Length: PrefixSize } || keyCheck is not { Length: CheckSize })
            throw new DamagedArchiveException(L.T("The backup's header is damaged."));

        var (key, check) = Keys(password, salt, iterations);
        if (!CryptographicOperations.FixedTimeEquals(check, keyCheck))
        {
            CryptographicOperations.ZeroMemory(key);
            // The format cannot tell a wrong password from a damaged salt or key check, so the message names both.
            throw new WrongPasswordException(L.T("The password is not right for this backup. If you are sure it is right, the backup file may be damaged."));
        }
        return new DecryptingStream(input, 12L + length, key, prefix, SHA256.HashData(header), chunk);
    }

    /// <summary>The hint in the header of a password-protected backup, or null (none typed, not protected, damaged).</summary>
    public static string? ReadHint(Stream input)
    {
        if (!input.CanSeek || !input.CanRead) return null;
        input.Position = 0;
        Span<byte> start = stackalloc byte[12];
        if (input.ReadAtLeast(start, 12, throwOnEndOfStream: false) < 12 || !start[..8].SequenceEqual(Magic)) return null;
        var length = BinaryPrimitives.ReadInt32LittleEndian(start[8..]);
        if (length is <= 0 or > MaxHeader) return null;
        var header = new byte[length];
        if (input.ReadAtLeast(header, length, throwOnEndOfStream: false) < length) return null;
        try
        {
            using var doc = JsonDocument.Parse(header);
            if (doc.RootElement.ValueKind != JsonValueKind.Object || !doc.RootElement.TryGetProperty("hint", out var h)
                || h.ValueKind != JsonValueKind.String) return null;
            // A file from elsewhere can hold anything: no control or direction characters, and the wizard's 200 at most.
            // Joiners (needed in some scripts and emoji) stay; direction overrides and controls go.
            var clean = new string(h.GetString()!.Where(ch => !char.IsControl(ch) && !IsDirectionMark(ch)).ToArray()).Trim();
            if (clean.Length > 200) clean = clean[..(char.IsHighSurrogate(clean[199]) ? 199 : 200)];
            return clean.Length == 0 ? null : clean;
        }
        catch (JsonException) { return null; }
    }

    private static bool IsDirectionMark(char c) => c is '\u200E' or '\u200F' or '\u061C' or (>= '\u202A' and <= '\u202E') or (>= '\u2066' and <= '\u2069');

    /// <summary>True when the stream starts with "CPMENC1\0". The position is left where it was.</summary>
    public static bool IsEncrypted(Stream s)
    {
        if (!s.CanSeek || !s.CanRead) return false;
        var at = s.Position;
        try
        {
            s.Position = 0;
            Span<byte> head = stackalloc byte[8];
            return s.ReadAtLeast(head, 8, throwOnEndOfStream: false) == 8 && head.SequenceEqual(Magic);
        }
        finally { s.Position = at; }
    }

    internal static (byte[] Key, byte[] Check) Keys(string password, byte[] salt, int iterations)
    {
        var pw = PasswordText.Normalize(password);
        var master = Rfc2898DeriveBytes.Pbkdf2(pw, salt, iterations, HashAlgorithmName.SHA256, 32);
        try
        {
            var key = HMACSHA256.HashData(master, "cpm-enc-v1"u8);
            var check = HMACSHA256.HashData(master, "cpm-check-v1"u8)[..CheckSize];
            return (key, check);
        }
        finally
        {
            CryptographicOperations.ZeroMemory(master);
            CryptographicOperations.ZeroMemory(pw);
        }
    }

    /// <summary>prefix(7) + chunk number(4, big-endian) + 1 for the last chunk, else 0.</summary>
    internal static void Nonce(Span<byte> nonce, ReadOnlySpan<byte> prefix, uint number, bool last)
    {
        prefix.CopyTo(nonce);
        BinaryPrimitives.WriteUInt32BigEndian(nonce[PrefixSize..], number);
        nonce[NonceSize - 1] = last ? (byte)1 : (byte)0;
    }
}

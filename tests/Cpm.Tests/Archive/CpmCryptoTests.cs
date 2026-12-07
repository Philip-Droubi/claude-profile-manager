// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.IO.Compression;
using System.Text;
using System.Text.Json;
using Cpm.Core.Archive;
using Cpm.Core.Jobs;
using Cpm.Tests.TestSupport;
using Xunit;

namespace Cpm.Tests.Archive;

public class CpmCryptoTests : ArchiveTestBase
{
    private const int Fast = 1000;                 // tests derive keys quickly; the app always uses 600,000
    private const int Chunk = 1024 * 1024;
    private const int RecordSize = Chunk + 16;         // a full chunk on disk: ciphertext and tag

    private static byte[] Data(int size, int seed = 7)
    {
        var b = new byte[size];
        new Random(seed).NextBytes(b);
        return b;
    }

    private static byte[] Encrypt(byte[] plain, string password)
    {
        using var ms = new MemoryStream();
        using (var enc = CpmCrypto.EncryptTo(ms, password, Fast))
        {
            // Writes of uneven sizes, as a zip writer makes them.
            var rnd = new Random(3);
            for (var at = 0; at < plain.Length;)
            {
                var n = Math.Min(plain.Length - at, rnd.Next(1, 300_000));
                enc.Write(plain, at, n);
                at += n;
            }
        }
        return ms.ToArray();
    }

    private static byte[] Decrypt(byte[] file, string password)
    {
        using var dec = CpmCrypto.DecryptFrom(new MemoryStream(file), password);
        using var ms = new MemoryStream();
        dec.CopyTo(ms);
        return ms.ToArray();
    }

    private static int DataStart(byte[] file) => 8 + 4 + BitConverter.ToInt32(file, 8);

    [Theory]
    [InlineData(0)]
    [InlineData(1)]
    [InlineData(1048576)]
    [InlineData(1048577)]
    [InlineData(5_000_000)]
    public void Round_trips(int size)
    {
        var plain = Data(size);
        var file = Encrypt(plain, "correct horse battery staple");
        Assert.True(CpmCrypto.IsEncrypted(new MemoryStream(file)));
        var chunks = Math.Max(1, (size + Chunk - 1) / Chunk);
        Assert.Equal(DataStart(file) + size + 16 * chunks, file.Length);
        Assert.Equal(plain, Decrypt(file, "correct horse battery staple"));
        using var dec = CpmCrypto.DecryptFrom(new MemoryStream(file), "correct horse battery staple");
        Assert.Equal(size, dec.Length);
        Assert.True(dec.CanSeek);
    }

    [Fact]
    public void Wrong_password_is_WrongPassword_not_Damaged()
    {
        var file = Encrypt(Data(5000), "right");
        Assert.Throws<WrongPasswordException>(() => CpmCrypto.DecryptFrom(new MemoryStream(file), "wrong"));
        Assert.Throws<WrongPasswordException>(() => CpmCrypto.DecryptFrom(new MemoryStream(file), "Right"));
        Assert.False(CpmCrypto.IsEncrypted(new MemoryStream(Encoding.ASCII.GetBytes("PK\u0003\u0004 not encrypted"))));
    }

    [Fact]
    public void Flipped_byte_in_chunk_3_names_chunk_3()
    {
        var plain = Data(3 * Chunk + 500_000);
        var file = Encrypt(plain, "pw");
        file[DataStart(file) + 2 * RecordSize + 1234] ^= 0x40;
        using var dec = CpmCrypto.DecryptFrom(new MemoryStream(file), "pw");
        var first = new byte[2 * Chunk];
        dec.ReadExactly(first);                       // chunks 1 and 2 still read
        Assert.Equal(plain.AsSpan(0, 2 * Chunk).ToArray(), first);
        var ex = Assert.Throws<DamagedArchiveException>(() => dec.ReadExactly(new byte[10]));
        Assert.Equal(3, ex.Chunk);
        Assert.Contains("3", ex.Message);
    }

    [Fact]
    public void Removed_last_chunk_is_damaged()
    {
        var file = Encrypt(Data(3 * Chunk), "pw");
        var cut = file[..^RecordSize];                    // whole last chunk gone: the new last chunk was never marked last
        Assert.Throws<DamagedArchiveException>(() => Decrypt(cut, "pw"));
        var torn = file[..^100];                      // cut inside the last chunk
        Assert.Throws<DamagedArchiveException>(() => Decrypt(torn, "pw"));
        var tiny = file[..(DataStart(file) + 10)];    // less than one tag
        Assert.Throws<DamagedArchiveException>(() => Decrypt(tiny, "pw"));
        var none = file[..DataStart(file)];           // no chunk at all
        Assert.Throws<DamagedArchiveException>(() => Decrypt(none, "pw"));
    }

    [Fact]
    public void Appended_chunk_is_damaged()
    {
        var file = Encrypt(Data(2 * Chunk + 10), "pw");
        var longer = file.Concat(file.AsSpan(DataStart(file), RecordSize).ToArray()).ToArray();
        Assert.Throws<DamagedArchiveException>(() => Decrypt(longer, "pw"));
    }

    [Fact]
    public void Swapped_chunks_are_damaged()
    {
        var file = Encrypt(Data(3 * Chunk + 7), "pw");
        var start = DataStart(file);
        var a = file.AsSpan(start, RecordSize).ToArray();
        file.AsSpan(start + RecordSize, RecordSize).CopyTo(file.AsSpan(start, RecordSize));
        a.CopyTo(file.AsSpan(start + RecordSize, RecordSize));
        Assert.Throws<DamagedArchiveException>(() => Decrypt(file, "pw"));
    }

    // The file with its header JSON changed by `change` (and the length field set to match).
    private static byte[] WithHeader(byte[] file, Func<string, string> change)
    {
        var text = Encoding.UTF8.GetString(file, 12, BitConverter.ToInt32(file, 8));
        var head = Encoding.UTF8.GetBytes(change(text));
        return file[..8].Concat(BitConverter.GetBytes(head.Length)).Concat(head).Concat(file[DataStart(file)..]).ToArray();
    }

    [Fact]
    public void Changed_header_is_damaged()
    {
        var file = Encrypt(Data(1000), "pw");
        var changed = WithHeader(file, t => t.Replace("\"chunkSize\":1048576", "\"chunkSize\":1048577"));
        Assert.NotEqual(file, changed);
        Assert.Throws<DamagedArchiveException>(() => Decrypt(changed, "pw"));
    }

    [Fact]
    public void Every_kind_of_header_damage_is_reported_as_damage()
    {
        var file = Encrypt(Data(1000), "pw");
        static string Swap(string t, string from, string to)
        {
            Assert.Contains(from, t);
            return t.Replace(from, to);
        }
        static string Field(string t, string name, string value) =>
            System.Text.RegularExpressions.Regex.Replace(t, "\"" + name + "\":\"[^\"]*\"", "\"" + name + "\":\"" + value + "\"");
        var damaged = new List<byte[]>
        {
            WithHeader(file, t => Swap(t, "\"kdf\"", "\"kdg\"")),                          // the kdf name hit by a bit flip
            WithHeader(file, t => Swap(t, "\"kdf\":\"pbkdf2-sha256\",", "")),              // kdf missing
            WithHeader(file, t => Field(t, "salt", "!!!!")),                               // not base64
            WithHeader(file, t => Field(t, "salt", "AAAAAAAAAAA=")),                       // 8 bytes
            WithHeader(file, t => Field(t, "noncePrefix", "AAAAAAAAAAA=")),                // 8 bytes
            WithHeader(file, t => Field(t, "keyCheck", "AAAAAAAAAAAAAAAAAAAA")),           // 15 bytes
            WithHeader(file, t => Swap(t, "\"iterations\":1000", "\"iterations\":99")),
            WithHeader(file, _ => "[1,2,3]"),
            WithHeader(file, _ => "{not json"),
            file[..8].Concat(BitConverter.GetBytes(0)).Concat(file[12..]).ToArray(),          // header length 0
            file[..8].Concat(BitConverter.GetBytes(70_000)).Concat(file[12..]).ToArray(),     // header length too big
            file[..20],                                                                        // header cut short
        };
        for (var i = 0; i < damaged.Count; i++)
        {
            var bad = damaged[i];
            var ex = Record.Exception(() => Decrypt(bad, "pw"));
            Assert.True(ex is DamagedArchiveException, "case " + i + ": " + (ex?.GetType().Name ?? "no exception"));
        }
        // A well-formed kdf this version does not know is a newer format, not damage.
        Assert.Throws<UnsupportedFormatException>(() => Decrypt(WithHeader(file, t => Swap(t, "pbkdf2-sha256", "argon2id")), "pw"));
    }

    [Fact]
    public void Wrong_password_message_mentions_that_the_file_may_be_damaged()
    {
        // A changed salt or keyCheck cannot be told apart from a wrong password; the message says so.
        var ex = Assert.Throws<WrongPasswordException>(() => Decrypt(Encrypt(Data(10), "pw"), "other"));
        Assert.Contains("damaged", ex.Message);
    }

    [Fact]
    public void Truncation_leaving_one_tag_of_the_next_chunk_is_damaged()
    {
        var file = Encrypt(Data(3 * Chunk + 500_000), "pw");
        Assert.Throws<DamagedArchiveException>(() => Decrypt(file[..(DataStart(file) + 2 * RecordSize + 16)], "pw"));
        Assert.Throws<DamagedArchiveException>(() => Decrypt(file[..(DataStart(file) + 16)], "pw"));
        Assert.Throws<DamagedArchiveException>(() => CpmCrypto.DecryptFrom(new MemoryStream(file[..(DataStart(file) + RecordSize + 16)]), "pw"));
        Assert.Empty(Decrypt(Encrypt(Array.Empty<byte>(), "pw"), "pw"));   // a real empty backup still opens
    }

    [Fact]
    public void Passwords_with_broken_characters_are_refused_not_merged()
    {
        Assert.Throws<ArgumentException>(() => PasswordText.Normalize("a\uD800"));
        Assert.Throws<ArgumentException>(() => PasswordText.Normalize("a\uDC00b"));
        Assert.Throws<ArgumentException>(() => CpmCrypto.EncryptTo(new MemoryStream(), "x\uD800", Fast));
        Assert.Equal(Encoding.UTF8.GetBytes("a\U0001F600"), PasswordText.Normalize("a\U0001F600"));   // a real pair is fine
    }

    [Fact]
    public void Format_matches_spec_section_10_computed_independently()
    {
        // Rebuilds keys, nonces and associated data straight from SPEC section 10 with the raw primitives, so a change in
        // the shared helpers (endianness, labels, flag byte, AAD) cannot pass by changing both sides at once.
        var plain = Data(Chunk + 123);
        var file = Encrypt(plain, "Cafe\u0301");
        Assert.Equal("CPMENC1\0"u8.ToArray(), file[..8]);
        var len = BitConverter.ToInt32(file, 8);
        var header = file[12..(12 + len)];
        using var doc = JsonDocument.Parse(header);
        var h0 = doc.RootElement;
        var salt = h0.GetProperty("salt").GetBytesFromBase64();
        var prefix = h0.GetProperty("noncePrefix").GetBytesFromBase64();
        var master = System.Security.Cryptography.Rfc2898DeriveBytes.Pbkdf2(Encoding.UTF8.GetBytes("Caf\u00E9"), salt,
            h0.GetProperty("iterations").GetInt32(), System.Security.Cryptography.HashAlgorithmName.SHA256, 32);
        var encKey = System.Security.Cryptography.HMACSHA256.HashData(master, Encoding.ASCII.GetBytes("cpm-enc-v1"));
        var check = System.Security.Cryptography.HMACSHA256.HashData(master, Encoding.ASCII.GetBytes("cpm-check-v1"))[..16];
        Assert.Equal(check, h0.GetProperty("keyCheck").GetBytesFromBase64());
        var aad = System.Security.Cryptography.SHA256.HashData(header);
        byte[] Nonce(uint n, bool last) =>
            prefix.Concat(new[] { (byte)(n >> 24), (byte)(n >> 16), (byte)(n >> 8), (byte)n, (byte)(last ? 1 : 0) }).ToArray();
        using var aes = new System.Security.Cryptography.AesGcm(encKey, 16);
        var start = 12 + len;
        var p0 = new byte[Chunk];
        aes.Decrypt(Nonce(0, false), file.AsSpan(start, Chunk), file.AsSpan(start + Chunk, 16), p0, aad);
        var p1 = new byte[123];
        aes.Decrypt(Nonce(1, true), file.AsSpan(start + RecordSize, 123), file.AsSpan(start + RecordSize + 123, 16), p1, aad);
        Assert.Equal(plain, p0.Concat(p1).ToArray());
        Assert.Equal(start + RecordSize + 123 + 16, file.Length);
    }

    [Fact]
    public void Random_seek_reads_match_plaintext()
    {
        var plain = Data(5_000_000);
        var file = Encrypt(plain, "pw");
        using var dec = CpmCrypto.DecryptFrom(new MemoryStream(file), "pw");
        var rnd = new Random(11);
        for (var i = 0; i < 200; i++)
        {
            var at = rnd.Next(0, plain.Length);
            var len = Math.Min(plain.Length - at, rnd.Next(1, 3 * Chunk));
            dec.Position = at;
            var got = new byte[len];
            dec.ReadExactly(got);
            Assert.True(plain.AsSpan(at, len).SequenceEqual(got), $"mismatch at {at} (+{len})");
        }
        dec.Seek(-10, SeekOrigin.End);
        Assert.Equal(10, dec.Read(new byte[100]));
        Assert.Equal(0, dec.Read(new byte[100]));
    }

    [Fact]
    public void Header_contains_no_profile_names_or_emails()
    {
        using var zipBytes = new MemoryStream();
        using (var zip = new ZipArchive(zipBytes, ZipArchiveMode.Create, true))
        using (var s = zip.CreateEntry("profiles/Work – Acme/manifest-like.json").Open())
            s.Write(Encoding.UTF8.GetBytes("{\"email\":\"alex@example.com\",\"name\":\"Work – Acme\"}"));
        var file = Encrypt(zipBytes.ToArray(), "pw");
        using var header = JsonDocument.Parse(file.AsMemory(12, BitConverter.ToInt32(file, 8)));
        Assert.Equal(new[] { "chunkSize", "iterations", "kdf", "keyCheck", "noncePrefix", "salt" },
            header.RootElement.EnumerateObject().Select(p => p.Name).OrderBy(n => n, StringComparer.Ordinal));
        Assert.Equal("pbkdf2-sha256", header.RootElement.GetProperty("kdf").GetString());
        Assert.Equal(16, header.RootElement.GetProperty("salt").GetBytesFromBase64().Length);
        Assert.Equal(7, header.RootElement.GetProperty("noncePrefix").GetBytesFromBase64().Length);
        var raw = Encoding.Latin1.GetString(file);
        Assert.DoesNotContain("alex@example.com", raw);
        Assert.DoesNotContain("Acme", raw);
    }

    [Fact]
    public void The_app_uses_600000_iterations_and_fresh_salt_and_nonces()
    {
        using var a = new MemoryStream();
        using (CpmCrypto.EncryptTo(a, "pw")) { }
        var bytes = a.ToArray();
        using var header = JsonDocument.Parse(bytes.AsMemory(12, BitConverter.ToInt32(bytes, 8)));
        Assert.Equal(600_000, header.RootElement.GetProperty("iterations").GetInt32());
        Assert.Equal(1_048_576, header.RootElement.GetProperty("chunkSize").GetInt32());
        var b = Encrypt(Data(10), "pw");
        var c = Encrypt(Data(10), "pw");
        Assert.NotEqual(b[12..DataStart(b)], c[12..DataStart(c)]);   // a new salt and nonce prefix every time
    }

    [Fact]
    public void Composed_and_decomposed_passwords_open_the_same_file()
    {
        var plain = Data(100_000);
        var file = Encrypt(plain, "Café 2026");
        Assert.Equal(plain, Decrypt(file, "Café 2026"));
        Assert.Equal(PasswordText.Normalize("Café"), PasswordText.Normalize("Café"));
        Assert.True(PasswordText.HasEdgeSpaces(" pw"));
        Assert.True(PasswordText.HasEdgeSpaces("pw\t"));
        Assert.False(PasswordText.HasEdgeSpaces("p w"));
    }

    [Fact]
    public void Arabic_password_works()
    {
        var plain = Data(70_000);
        var file = Encrypt(plain, "كلمة السر ٢٠٢٦");
        Assert.Equal(plain, Decrypt(file, "كلمة السر ٢٠٢٦"));
        Assert.Throws<WrongPasswordException>(() => Decrypt(file, "كلمة السر 2026"));
    }

    [Fact]
    public void Zip_inside_encrypted_stream_reads_entries()
    {
        using var file = new MemoryStream();
        using (var enc = CpmCrypto.EncryptTo(file, "pw", Fast))
        using (var zip = new ZipArchive(enc, ZipArchiveMode.Create, leaveOpen: true))
            for (var i = 0; i < 5; i++)
            {
                using var s = zip.CreateEntry("profiles/p/codeConfig/f" + i + ".bin").Open();
                s.Write(Data(700_000, i));
            }
        using var dec = CpmCrypto.DecryptFrom(new MemoryStream(file.ToArray()), "pw");
        using var read = new ZipArchive(dec, ZipArchiveMode.Read);
        Assert.Equal(5, read.Entries.Count);
        using var e3 = read.GetEntry("profiles/p/codeConfig/f3.bin")!.Open();
        using var ms = new MemoryStream();
        e3.CopyTo(ms);
        Assert.Equal(Data(700_000, 3), ms.ToArray());
    }

    // ------------------------------------------------------------------ the backup file with a password

    [Fact]
    public void Password_backup_is_encrypted_and_opens_with_its_password_only()
    {
        var req = Req(BackupPreset.FullCopyThisPc, "omair") with { Password = "correct horse battery staple" };
        var result = Backup(req);
        using (var fs = File.OpenRead(result.ArchivePath)) Assert.True(CpmCrypto.IsEncrypted(fs));
        var raw = Encoding.Latin1.GetString(File.ReadAllBytes(result.ArchivePath));
        foreach (var secret in new[] { FakeHome.FakeApiKey, FakeHome.FakeRefreshToken, FakeHome.FakeOauthToken, "omair@example.com", "omair" })
            Assert.DoesNotContain(secret, raw);

        using (var r = ArchiveReader.Open(result.ArchivePath, "correct horse battery staple"))
        {
            Assert.True(r.Manifest.IncludesSignIn);
            Assert.True(r.Verify(new CancelFlag(), new Sink()).Ok);
            Assert.Contains(r.Manifest.Files, f => f.Rel == "Local State");
        }
        Assert.Throws<WrongPasswordException>(() => ArchiveReader.Open(result.ArchivePath, "wrong"));
        Assert.Throws<WrongPasswordException>(() => ArchiveReader.Open(result.ArchivePath, null));
    }

    [Fact]
    public void Damaged_chunk_in_a_password_backup_is_named_by_verify()
    {
        var big = Path.Combine(h.ExtraConfig("omair"), "projects", Cpm.Core.Claude.ProjectFolderName.Encode(projectDir), "big.jsonl");
        // Random base64 hardly compresses, so the transcript fills several chunks of the archive.
        var sb = new StringBuilder();
        for (var i = 0; i < 40; i++) sb.Append("{\"type\":\"user\",\"x\":\"").Append(Convert.ToBase64String(Data(80_000, i))).Append("\"}\n");
        File.WriteAllText(big, sb.ToString());
        var result = Backup(Req(BackupPreset.Move, "omair") with { Password = "pw" });
        var bytes = File.ReadAllBytes(result.ArchivePath);
        Assert.True(bytes.Length > DataStart(bytes) + 3 * RecordSize, "the archive should span more than three chunks");
        bytes[DataStart(bytes) + RecordSize + 50] ^= 1;   // inside chunk 2, which holds the big transcript
        File.WriteAllBytes(result.ArchivePath, bytes);
        using var r = ArchiveReader.Open(result.ArchivePath, "pw");
        var v = r.Verify(new CancelFlag(), new Sink());
        Assert.False(v.Ok);
        Assert.Contains(v.Damaged, d => d.EndsWith("big.jsonl"));
    }
}

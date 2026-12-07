// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Security.Cryptography;
using Cpm.Core.Localization;

namespace Cpm.Core.Archive;

/// <summary>
/// Seekable, read-only view of the plain zip inside an encrypted backup (see CpmCrypto). Chunks have a fixed size, so
/// any position maps to one chunk; each chunk is checked against its tag when it is read, and only the chunk being
/// read is kept in memory. A chunk that fails is reported by its number (1-based). The input stream is left open.
/// </summary>
internal sealed class DecryptingStream : Stream
{
    private readonly Stream _in;
    private readonly long _dataStart, _record, _lastRecord, _chunks, _length;
    private readonly int _chunkSize;
    private readonly AesGcm _aes;
    private readonly byte[] _key, _prefix, _aad, _plain, _cipher;
    private readonly byte[] _nonce = new byte[CpmCrypto.NonceSize];
    private long _cached = -1;
    private int _cachedLength;
    private long _pos;
    private bool _closed;

    public DecryptingStream(Stream input, long dataStart, byte[] key, byte[] prefix, byte[] aad, int chunkSize)
    {
        _in = input;
        _dataStart = dataStart;
        _chunkSize = chunkSize;
        _record = chunkSize + CpmCrypto.TagSize;
        var encrypted = input.Length - dataStart;
        if (encrypted < CpmCrypto.TagSize)
        {
            CryptographicOperations.ZeroMemory(key);
            throw new DamagedArchiveException(L.T("The backup is cut short. It is damaged."));
        }
        _chunks = (encrypted + _record - 1) / _record;
        _lastRecord = encrypted - (_chunks - 1) * _record;
        if (_lastRecord < CpmCrypto.TagSize || _chunks > uint.MaxValue)
        {
            CryptographicOperations.ZeroMemory(key);
            throw new DamagedArchiveException(L.T("The backup is cut short. It is damaged."));
        }
        _length = encrypted - _chunks * CpmCrypto.TagSize;
        _key = key;
        _prefix = prefix;
        _aad = aad;
        _aes = new AesGcm(key, CpmCrypto.TagSize);
        _plain = new byte[chunkSize];
        _cipher = new byte[_record];
        // Check the last chunk now: only it carries the last-chunk flag, so this is what proves the file was not cut
        // off — even when the cut leaves an empty "last chunk" that reading would never reach.
        try { Load(_chunks - 1); }
        catch
        {
            Dispose();
            throw;
        }
    }

    public override bool CanRead => !_closed;
    public override bool CanSeek => !_closed;
    public override bool CanWrite => false;
    public override long Length => _length;

    public override long Position
    {
        get => _pos;
        set
        {
            ArgumentOutOfRangeException.ThrowIfNegative(value);
            _pos = value;
        }
    }

    public override int Read(byte[] buffer, int offset, int count) => Read(buffer.AsSpan(offset, count));

    public override int Read(Span<byte> buffer)
    {
        ObjectDisposedException.ThrowIf(_closed, this);
        if (buffer.IsEmpty || _pos >= _length) return 0;
        var index = _pos / _chunkSize;
        var offset = (int)(_pos % _chunkSize);
        Load(index);
        var n = Math.Min(buffer.Length, _cachedLength - offset);
        if (n <= 0) return 0;
        _plain.AsSpan(offset, n).CopyTo(buffer);
        _pos += n;
        return n;
    }

    private void Load(long index)
    {
        if (_cached == index) return;
        _cached = -1;
        var last = index == _chunks - 1;
        var recordLength = (int)(last ? _lastRecord : _record);
        var plainLength = recordLength - CpmCrypto.TagSize;
        _in.Position = _dataStart + index * _record;
        if (_in.ReadAtLeast(_cipher.AsSpan(0, recordLength), recordLength, throwOnEndOfStream: false) < recordLength)
            throw Damaged(index);
        CpmCrypto.Nonce(_nonce, _prefix, (uint)index, last);
        try
        {
            _aes.Decrypt(_nonce, _cipher.AsSpan(0, plainLength), _cipher.AsSpan(plainLength, CpmCrypto.TagSize), _plain.AsSpan(0, plainLength), _aad);
        }
        catch (CryptographicException)
        {
            CryptographicOperations.ZeroMemory(_plain);
            throw Damaged(index);
        }
        _cached = index;
        _cachedLength = plainLength;
    }

    private static DamagedArchiveException Damaged(long index) =>
        new(L.F("Part {0} of the backup is damaged or was changed, so the files in it cannot be trusted.", index + 1), (int)Math.Min(int.MaxValue, index + 1));

    public override long Seek(long offset, SeekOrigin origin)
    {
        Position = origin switch
        {
            SeekOrigin.Begin => offset,
            SeekOrigin.Current => _pos + offset,
            _ => _length + offset,
        };
        return _pos;
    }

    public override void Flush() { }
    public override void SetLength(long value) => throw new NotSupportedException();
    public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing && !_closed)
        {
            _closed = true;
            _aes.Dispose();
            CryptographicOperations.ZeroMemory(_key);
            CryptographicOperations.ZeroMemory(_plain);
        }
        base.Dispose(disposing);
    }
}

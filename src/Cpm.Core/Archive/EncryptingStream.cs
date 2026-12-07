// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using System.Security.Cryptography;

namespace Cpm.Core.Archive;

/// <summary>
/// Write-only, forward-only AES-256-GCM chunk writer (see CpmCrypto). A full chunk is only sealed once more data
/// arrives, so the chunk sealed on Dispose is always the one marked last; an empty backup still gets one (empty) last
/// chunk, so cutting a file off is always noticed. The output stream is left open.
/// </summary>
internal sealed class EncryptingStream : Stream
{
    private readonly Stream _out;
    private readonly AesGcm _aes;
    private readonly byte[] _key, _prefix, _aad, _plain, _cipher;
    private readonly byte[] _tag = new byte[CpmCrypto.TagSize];
    private readonly byte[] _nonce = new byte[CpmCrypto.NonceSize];
    private int _filled;
    private uint _number;
    private long _written;
    private bool _closed;

    public EncryptingStream(Stream output, byte[] key, byte[] prefix, byte[] aad, int chunkSize)
    {
        _out = output;
        _key = key;
        _prefix = prefix;
        _aad = aad;
        _aes = new AesGcm(key, CpmCrypto.TagSize);
        _plain = new byte[chunkSize];
        _cipher = new byte[chunkSize];
    }

    public override bool CanRead => false;
    public override bool CanSeek => false;
    public override bool CanWrite => !_closed;
    public override long Length => throw new NotSupportedException();
    public override long Position { get => _written; set => throw new NotSupportedException(); }

    public override void Write(byte[] buffer, int offset, int count) => Write(buffer.AsSpan(offset, count));

    public override void Write(ReadOnlySpan<byte> data)
    {
        ObjectDisposedException.ThrowIf(_closed, this);
        while (!data.IsEmpty)
        {
            if (_filled == _plain.Length) Seal(last: false);
            var n = Math.Min(_plain.Length - _filled, data.Length);
            data[..n].CopyTo(_plain.AsSpan(_filled));
            _filled += n;
            _written += n;
            data = data[n..];
        }
    }

    private void Seal(bool last)
    {
        if (_number == uint.MaxValue) throw new IOException(Localization.L.T("The backup is too large to protect with a password."));
        CpmCrypto.Nonce(_nonce, _prefix, _number, last);
        _aes.Encrypt(_nonce, _plain.AsSpan(0, _filled), _cipher.AsSpan(0, _filled), _tag, _aad);
        _out.Write(_cipher, 0, _filled);
        _out.Write(_tag);
        _number++;
        _filled = 0;
    }

    /// <summary>Flushes what is sealed; the open chunk is sealed only on Dispose.</summary>
    public override void Flush() => _out.Flush();

    public override int Read(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
    public override void SetLength(long value) => throw new NotSupportedException();

    protected override void Dispose(bool disposing)
    {
        if (disposing && !_closed)
        {
            _closed = true;
            try
            {
                Seal(last: true);
                _out.Flush();
            }
            finally
            {
                _aes.Dispose();
                CryptographicOperations.ZeroMemory(_key);
                CryptographicOperations.ZeroMemory(_plain);
            }
        }
        base.Dispose(disposing);
    }
}

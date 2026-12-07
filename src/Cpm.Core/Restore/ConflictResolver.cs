// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Cpm.Core.Safety;

namespace Cpm.Core.Restore;

/// <summary>Identical: skip. ExistingIsPrefix: the backup continued the session, fast-forward. IncomingIsPrefix: this
/// PC continued it, keep it. Different: both sides changed; the conflict policy decides.</summary>
public enum ConflictKind { Identical, ExistingIsPrefix, IncomingIsPrefix, Different }

public static class ConflictResolver
{
    private const int Block = 64 * 1024;

    /// <summary>Compares the file on this PC with the incoming bytes, streaming both (transcripts can be large).</summary>
    public static ConflictKind Classify(string existingPath, Stream incoming)
    {
        using var existing = SafeFs.OpenShared(existingPath);
        var a = new byte[Block];
        var b = new byte[Block];
        while (true)
        {
            var na = existing.ReadAtLeast(a, Block, throwOnEndOfStream: false);
            var nb = incoming.ReadAtLeast(b, Block, throwOnEndOfStream: false);
            var n = Math.Min(na, nb);
            if (!a.AsSpan(0, n).SequenceEqual(b.AsSpan(0, n))) return ConflictKind.Different;
            if (na == nb)
            {
                if (na < Block) return ConflictKind.Identical;
                continue;
            }
            // One side ended (a short read only happens at the end): the shorter one is a prefix of the other.
            return na < nb ? ConflictKind.ExistingIsPrefix : ConflictKind.IncomingIsPrefix;
        }
    }
}

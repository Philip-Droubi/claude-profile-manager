// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
namespace Cpm.Core.Safety;

/// <summary>What a delete or clean did: items done, items that failed (with why), and bytes freed.</summary>
public sealed class OpCounter
{
    public int Ok;
    public int Failed;
    public long Bytes;
    public List<string> Errors { get; } = new();

    public void Add(OpCounter other)
    {
        Ok += other.Ok;
        Failed += other.Failed;
        Bytes += other.Bytes;
        Errors.AddRange(other.Errors);
    }
}

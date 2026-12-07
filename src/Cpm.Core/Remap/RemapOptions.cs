// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
namespace Cpm.Core.Remap;

/// <summary>What a move rewrites besides the structural keys (cwd, relocatedCwd, …, which are always rewritten).</summary>
/// <param name="WholeValuePaths">Any JSON string that is a whole path under a mapped root (file_path, path, …). On by default.</param>
/// <param name="PathsInText">Paths inside longer text (messages, tool output). Off by default.</param>
public sealed record RemapOptions(bool WholeValuePaths = true, bool PathsInText = false);

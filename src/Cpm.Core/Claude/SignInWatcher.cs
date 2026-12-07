// Profile Manager for Claude - Copyright (C) 2026 Philip Droubi - https://github.com/Philip-Droubi
// Free software under the GNU GPL v3 with additional terms (section 7): see LICENSE and NOTICE.
using Cpm.Core.Jobs;

namespace Cpm.Core.Claude;

public enum SignInOutcome { SignedIn, SameAccountAsOther, TimedOut, Cancelled }

/// <summary>
/// Waits for a new profile's sign-in (SPEC L3): Claude writes lastKnownAccountUuid to config.json, or Claude Code
/// writes oauthAccount to its .claude.json. Polls every 2 seconds. Signing in to an account another profile already
/// uses is reported, since both profiles would then show the same chats.
/// </summary>
public sealed class SignInWatcher
{
    private readonly TimeSpan _poll;

    public SignInWatcher(TimeSpan? pollInterval = null) => _poll = pollInterval ?? TimeSpan.FromSeconds(2);

    public static readonly TimeSpan DefaultTimeout = TimeSpan.FromMinutes(10);

    public async Task<(SignInOutcome, AccountInfo?)> WaitAsync(Profile p, IReadOnlyList<Profile> others, TimeSpan timeout, CancelFlag c)
    {
        var deadline = DateTime.UtcNow + timeout;
        while (true)
        {
            if (c.IsSet) return (SignInOutcome.Cancelled, null);
            var account = await Task.Run(() => AccountReader.Read(p));
            if (account.AccountId != null || account.Email != null)
            {
                var same = account.AccountId != null && others.Any(o => AccountReader.Read(o).AccountId == account.AccountId);
                return (same ? SignInOutcome.SameAccountAsOther : SignInOutcome.SignedIn, account);
            }
            if (DateTime.UtcNow >= deadline) return (SignInOutcome.TimedOut, null);
            await Task.Delay(_poll);
        }
    }
}

Profile Manager for Claude
==========================

All your Claude accounts on one computer, in one calm place. Open the right account, keep your local sessions
safe, move them to a new PC, and free the space Claude wastes. Nothing changes until you confirm.

Unofficial - not made by Anthropic.


What it does
------------
- Profiles: each profile is a separate Claude Desktop with its own account, chats, sessions and settings. Add,
  rename, recolour and delete profiles; each one gets a desktop and Start menu shortcut ("Claude <name>").
- Sessions: lists the local Claude Code sessions of every profile (Code tab and terminal), shows which ones Claude's
  retention will delete soon, and opens, exports or backs them up.
- Backup & move: backs up profiles or single sessions into one .cpm file, optionally protected with a password.
  Restores a backup as a new profile, into a profile or in place of one. "Move to another PC" packs your profiles
  and unpacks them on the new PC, also when the user name or drive letters differ.
- Clean up: measures Claude's caches, logs, old versions and old sessions, and frees what you tick.
- Health: checks Claude's install, shortcuts, sessions saved in the wrong folder and sessions Claude will delete
  soon, with a Fix button where one can help. "Copy report" leaves out your home folder, e-mail addresses and user
  name.


What it never does
------------------
- It never reads your sign-in tokens or passwords. Sign-in data is never put in a backup, except in "Full copy for
  this PC", which needs a password.
- It never deletes or moves the main profile's folders.
- Deleted profiles and sessions go to a quarantine for 7 days first, so they can be brought back, and so do some
  cleaned items (leftovers of deleted profiles, old launchers, old backup folders, old sessions). Other cleaned items
  (caches, logs, temporary files, old Claude Code versions, old undo history, old automatic backups) are deleted at
  once; each row in Clean up says which. "Deleted items kept for undo" in Clean up deletes the quarantine for good
  earlier, after you type how many items there are.
- It does not change a profile's data while its Claude is open (only old log files can be cleaned then): close it
  first (the app offers a Close button).
- Your chats with Claude are kept in your Claude account online, not on this PC. To keep a copy of them, use
  Claude's official export.


Requirements
------------
- Windows 10 or 11, with Claude Desktop installed (Microsoft Store or standalone). Open Claude once before you add
  profiles.
- About 200 MB of free space for the app, and room for your backups.


Getting started
---------------
1. Close Claude.
2. Start Profile Manager for Claude. The first run finds your profiles, offers to import profiles made with the old
   scripts, and suggests a backup folder.
3. Add a profile, open it with its shortcut, and sign in with the account it should use.
4. Make a first backup on the Backup & move tab.

The app can run from where it is, or be installed for your user (About > Install on this PC). Installed, the
shortcuts keep working if you move or delete the downloaded file.


Where the app keeps its files
-----------------------------
- Settings, the list of profiles, the activity history and the quarantine: %LOCALAPPDATA%\ClaudeProfileManager
- Backups: the folder you choose (by default "Claude Backups" on a drive with room).
- Each profile's own files stay where Claude keeps them.


Moving to a new PC
------------------
1. On the new PC: install Claude, open it once, then close it.
2. Install this app.
3. Copy the backup file (.cpm) to the new PC.
4. Open it with this app (Backup & move > Move to another PC > Unpack).
5. Sign in to each profile with the account it used.
6. Bring your project folders, or choose where they are when you unpack.
Moving Cowork sessions is not tested yet.


License
-------
Profile Manager for Claude by Philip Droubi - https://github.com/Philip-Droubi
Copyright (C) 2026 Philip Droubi. Free and open source under the GNU General Public License v3 (version 3 only),
with additional terms (section 7): see LICENSE.txt and NOTICE.txt. "Claude" is a trademark of Anthropic; this app is
not made, endorsed or supported by Anthropic.

Tips & FAQ contains the user guide. In About, deleted backups and sessions can be brought back for 7 days.

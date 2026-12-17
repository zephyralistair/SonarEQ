# Changelog

## 0.1.1

- Check both preset IDs with GG after a change. If the first read is inconclusive, read once more without repeating the write.
- Use **Read presets** to inspect both outputs and actual presets, including while switching is paused.
- Add an optional Windows sign-in shortcut. Leave existing manual shortcuts intact.
- Use Simplified Chinese or English based on the Windows display language. A new installation starts with empty rules. Existing 0.1.0 profiles load unchanged.
- Include regression tests for stale responses, lost acknowledgements and shortcut ownership.

## 0.1.0

- Initial Windows tray application with Game and Chat rules, GG event handling, manual sync and optional 30-second routing checks.

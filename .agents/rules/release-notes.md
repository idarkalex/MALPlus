---
trigger: model_decision
description: Read before writing or updating RELEASE_NOTES.md, patch notes, or GitHub release descriptions.
---

# Release & Patch Notes Style

- **Always write user-friendly notes:** Describe what changed from the user's perspective in plain, clear language.
- **Avoid internal jargon:** Do **not** include class names, method names, file paths, XAML style keys, compiler flags, or internal refactoring details.
- **Review the full diff since the last tag:** Check `git diff --stat` and untracked files since the previous release tag so major new features, platform fixes, and UX polish are not left out.
- **Group clearly:** Organize under short scannable sections (e.g., What's New, Design & Navigation, Performance & Reliability, Bug Fixes).

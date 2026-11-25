# Nook — Subject Line A/B Matrix, CTAs & Cross-Channel Snippets

Companion copy sheet for the 15-email suite in [`marketing/email-campaign/`](README.md). Every line adheres to Nook's calm, honest voice (*"Your secrets, simply kept."*) and avoids overstated security promises.

---

## 1. Subject Line & Preview Text A/B Matrix

| ID | Sequence & Timing | Subject A (Calm / Brand) | Subject B (Direct / Utility) | Preview Text |
|---|---|---|---|---|
| **A0** | Confirm (Immediate) | Confirm your Nook updates signup | One click to join the Nook list | Confirm your email so we only write when there is real news. |
| **A1** | Waitlist (Day 0) | You’re on the Nook list — a calmer home for your secrets | Welcome to Nook (no cloud account required) | Passwords, recovery codes and private notes, simply kept on your desk. |
| **A2** | Waitlist (Day 3) | Honest security: what Nook protects—and what it doesn’t promise | Why Nook has no cloud account (and what that means for backups) | No buzzwords. Just clear local encryption and honest tradeoffs. |
| **A3** | Waitlist (Day 7) | Good things take a little care (plus a peek at the Nook demo) | Try the fictional Nook demo while we finish security review | See how finding a secret feels—without entering any real data. |
| **A4** | Pilot (On Invite) | Your Nook Private Pilot invite is ready | Test-drive Nook (start with sample data first) | Download the pilot build, test a backup restore, and tell us what breaks. |
| **B1** | Launch (Day 0) | Meet Nook — your secrets, simply kept | Nook is live for macOS & Windows (offline, keyboard-first) | Summon passwords, 2FA codes and private notes in one shortcut. |
| **B2** | Launch (+3 Days) | Stop digging through old `.env` files for API keys | Built for terminals, `.env` files, JWTs and SSH keys | Directory scanner, `.env` drift diff and local CLI secret runner. |
| **B3** | Launch (+6 Days) | Move from 1Password, Bitwarden or KeePass—100% offline | Switch vaults in 3 minutes (and verify your backup works) | Offline CSV/JSON/XML/`.1pux` import + printable recovery sheets. |
| **C1** | Onboard (Day 0) | Your first 2 minutes with Nook | Start here: 3 steps to lock in your Nook vault | Set your shortcut, pick your protection mode, and restore-test a backup. |
| **C2** | Onboard (Day 2) | Keep Personal, Work and Travel vaults cleanly separated | Colour-code your vaults so you always know which one is open | Isolated `.nook` vaults, 9 pastel themes and interactive Markdown checklists. |
| **C3** | Onboard (Day 5) | 4 shortcuts that make Nook feel instantaneous | Audit weak secrets, expiring tokens and 2FA codes locally | Keyboard flow, QR 2FA import, Security Health and 30-day Trash. |
| **C4** | Onboard (Day 10) | Take Nook on a USB drive (with `--readonly` & Safe Eject) | Running Nook Portable on the road—and honest host limits | Self-contained `.\NookData\`, enforced read-only mode and opt-in CLI. |
| **D1** | Re-Engage (+30d) | Still digging through sticky notes and `.env` files? | A quick check-in from Nook | If Nook wasn’t quite right yet, reply with what was missing. |
| **D2** | Changelog | Nook `{{version}}` — `{{headline_improvement}}` | What’s new in Nook `{{version}}` | Verified downloads, SHA-256 checksums and upgrade notes inside. |
| **T1** | Transactional | Your Nook download & verification checklist | Verify your Nook installer (SHA-256 guide) | Direct download link, SHA-256 check commands and first-backup reminder. |

---

## 2. CTA Button Copy Bank

Use one primary CTA button per email; pair download CTAs with a quiet secondary link to `{{checksum_url}}`.

- **Pre-Launch / Demo:** `Try the fictional demo →` · `Read the launch status →` · `Confirm my email →`
- **Private Pilot:** `Download Nook Pilot →` · `Read the Pilot Quick-Start →`
- **Public Launch:** `Download Nook for Mac & Windows →` · `See Nook in action →` · `Import your vault offline →`
- **Onboarding & Docs:** `Read the backup guide →` · `Explore Portable & CLI docs →` · `Verify SHA-256 checksums →`

---

## 3. Newsletter Sponsorship & Social Cross-Promo Blurbs

### Short Newsletter Ad (60–75 words)
> **Nook — Your secrets, simply kept.**  
> Tired of bloated browser vaults and mandatory cloud accounts? Nook is a calm, offline-first desktop vault for macOS and Windows that lives quietly in your menu bar or system tray. Press one shortcut (`⌥ Space` / `Alt + Space`) to find passwords, 2FA codes, API keys, and Markdown notes—stored locally in `NOOKv3` encrypted files (Argon2id + AES-256-GCM) with zero hype. [Explore Nook →]({{site_url}})

### Developer Newsletter Ad (70–85 words)
> **Keep `.env` secrets, SSH keys, and 2FA codes out of stray text files.**  
> Nook is an offline, keyboard-first vault for macOS and Windows built for people who live in the terminal. Summon it over any app, scan project directories for forgotten keys, diff local `.env` files against organised vault folders, inspect JWTs offline, and inject secrets into commands via `nook-cli`—no mandatory cloud server, no browser extension bloat. [See how Nook works →]({{site_url}})

### Launch Announcement Post (Mastodon / Bluesky / X / LinkedIn)
> Meet **nook.** — your secrets, simply kept.  
>  
> A calm, offline-first desktop vault for macOS & Windows:  
> • Global summon (`⌥ Space` / `Alt + Space`) + Quick-Paste  
> • Local `NOOKv3` encryption (Argon2id + AES-256-GCM + optional keyfile)  
> • Isolated vaults with 9 pastel light/dark themes  
> • Offline import from Bitwarden, 1Password, KeePass & browsers  
> • `.env` drift diff, directory scanner, Ed25519 SSH keygen & local CLI  
>  
> No mandatory cloud account. Honest about backups and tradeoffs.  
> `{{site_url}}`

---

## 4. Recommended Testing Order

1. **Test Subject A vs. Subject B** on 20% of the list (10% / 10%) for 4 hours, auto-send winner on opens (for `A1`–`A3`) or clicks (for `B1`–`B3`).
2. **Segment after `A1`:** Tag subscribers who click developer links or reply mentioning `.env`/CLI/SSH as `segment:developer`; send `B2` and `C4` with higher priority to that segment while keeping `B1`/`C1`/`C2` universal.
3. **Never measure opens with invasive third-party pixels** if you promise minimal tracking—prioritise click-throughs, replies, verified downloads, and low unsubscribes.

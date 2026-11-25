#!/usr/bin/env python3
"""Render all 15 Nook marketing & transactional emails (HTML + plain text + manifest + preview)
and enforce Nook's privacy & security copy compliance rules.
"""

from __future__ import annotations

import html
import json
import re
import textwrap
from pathlib import Path

ROOT = Path(__file__).resolve().parent
BASE_TEMPLATE = (ROOT / "templates" / "email-base-template.html").read_text(encoding="utf-8")
HTML_DIR = ROOT / "html"
TEXT_DIR = ROOT / "text"

BANNED_PHRASES = [
    "zero footprint",
    "zero host traces",
    "zero traces",
    "unhackable",
    "military-grade",
    "military grade",
    "bank-grade",
    "bank grade",
    "seamless cloud sync",
    "syncs automatically",
    "automatic multi-device",
    "end-to-end encrypted cloud",
    "never overwrite",
    "guaranteed screen",
    "getnook.app",
    "nookvault.io",
]


def p(text_html: str) -> str:
    return (
        f'<p class="text-primary" style="margin:0 0 15px 0;font-size:15px;'
        f'line-height:1.62;color:#24352c;">{text_html}</p>'
    )


def muted_p(text_html: str) -> str:
    return (
        f'<p class="text-muted" style="margin:0 0 15px 0;font-size:13.5px;'
        f'line-height:1.58;color:#68786c;">{text_html}</p>'
    )


def h2(title: str) -> str:
    return (
        f'<h2 class="text-primary" style="margin:22px 0 10px 0;font-family:Georgia,\'Times New Roman\',serif;'
        f'font-size:19px;font-weight:400;line-height:1.3;color:#24352c;">{title}</h2>'
    )


def kbd(label: str) -> str:
    return (
        f'<span class="kbd-pill" style="display:inline-block;padding:1px 6px;border-radius:5px;'
        f'background-color:#edf6ef;border:1px solid #dfe9df;font-family:ui-monospace,SFMono-Regular,'
        f'\'Cascadia Mono\',Consolas,monospace;font-size:12.5px;color:#24352c;">{label}</span>'
    )


def code_inline(text: str) -> str:
    return (
        f'<code class="kbd-pill" style="padding:1px 5px;border-radius:4px;background-color:#edf6ef;'
        f'border:1px solid #dfe9df;font-family:ui-monospace,SFMono-Regular,\'Cascadia Mono\',Consolas,'
        f'monospace;font-size:13px;color:#24352c;">{text}</code>'
    )


def bullets(items: list[tuple[str, str]]) -> str:
    rows = []
    for lead, body in items:
        rows.append(
            '<tr>'
            '<td valign="top" width="18" class="kicker-text" style="padding:0 8px 10px 0;'
            'font-size:14px;line-height:1.6;color:#3e7655;">&#8226;</td>'
            '<td class="text-primary" style="padding:0 0 10px 0;font-size:14.5px;line-height:1.6;'
            f'color:#24352c;"><strong>{lead}</strong> {body}</td>'
            '</tr>'
        )
    return (
        '<table role="presentation" width="100%" cellspacing="0" cellpadding="0" border="0" '
        'style="margin:6px 0 14px 0;">' + "".join(rows) + "</table>"
    )


def callout(tone: str, label: str, body_html: str) -> str:
    bg_map = {"mint": "#edf6ef", "lilac": "#f2eff9", "butter": "#fbf7e4"}
    bg = bg_map[tone]
    return (
        f'<table role="presentation" width="100%" cellspacing="0" cellpadding="0" border="0" '
        f'style="margin:18px 0;"><tr>'
        f'<td class="callout-{tone}" style="background-color:{bg};border:1px solid #dfe9df;'
        f'border-radius:10px;padding:15px 18px;">'
        f'<p class="kicker-text" style="margin:0 0 5px 0;font-family:ui-monospace,SFMono-Regular,'
        f'\'Cascadia Mono\',Consolas,monospace;font-size:11px;font-weight:600;letter-spacing:0.08em;'
        f'text-transform:uppercase;color:#3e7655;">{label}</p>'
        f'<p class="text-primary" style="margin:0;font-size:14px;line-height:1.58;color:#24352c;">'
        f'{body_html}</p></td></tr></table>'
    )


def cta(primary_label: str, primary_url: str, secondary: list[tuple[str, str]] | None = None) -> str:
    sec_html = ""
    if secondary:
        links = " &nbsp;&middot;&nbsp; ".join(
            f'<a href="{u}" class="accent-link" style="color:#3e7655;text-decoration:underline;">{lbl}</a>'
            for lbl, u in secondary
        )
        sec_html = (
            f'<p class="text-muted" style="margin:11px 0 0 0;font-size:13px;line-height:1.5;'
            f'color:#68786c;">{links}</p>'
        )
    return (
        '<table role="presentation" cellspacing="0" cellpadding="0" border="0" style="margin:22px 0 18px 0;">'
        '<tr><td style="border-radius:999px;background-color:#3e7655;">'
        f'<a href="{primary_url}" class="btn-primary" style="display:inline-block;padding:12px 22px;'
        f'border-radius:999px;background-color:#3e7655;color:#ffffff;font-size:14.5px;font-weight:600;'
        f'text-decoration:none;">{primary_label}</a>'
        f'</td></tr></table>{sec_html}'
    )


def code_block(lines: list[str]) -> str:
    escaped = "<br>".join(html.escape(line) for line in lines)
    return (
        '<table role="presentation" width="100%" cellspacing="0" cellpadding="0" border="0" '
        'style="margin:14px 0 18px 0;"><tr>'
        '<td class="callout-mint" style="background-color:#edf6ef;border:1px solid #dfe9df;'
        'border-radius:10px;padding:14px 16px;font-family:ui-monospace,SFMono-Regular,'
        '\'Cascadia Mono\',Consolas,monospace;font-size:12.5px;line-height:1.6;color:#24352c;">'
        f'{escaped}</td></tr></table>'
    )


EMAILS = [
    {
        "id": "A0",
        "slug": "A0-double-opt-in-confirm",
        "sequence": "A — Pre-Launch & Waitlist",
        "kind": "transactional",
        "releaseGate": "pre-launch-safe",
        "trigger": "Immediately on waitlist signup",
        "segment": "All new signups",
        "subjectA": "Confirm your Nook updates signup",
        "subjectB": "One click to join the Nook list",
        "preheader": "Confirm your email so we only write when there is real news.",
        "badge": "CONFIRM EMAIL",
        "kicker": "ONE QUICK STEP",
        "headlineHtml": "Confirm your spot on the <em>Nook</em> list.",
        "bodyHtml": "".join([
            p("Hi {{first_name}},"),
            p("Someone (hopefully you) asked to hear when <strong>Nook</strong>—our simple, offline desktop vault for macOS and Windows—opens its private pilot and public release."),
            p("Click below to confirm your email address. We send only quiet, useful updates—no spam, no weekly filler."),
            cta("Confirm my email &rarr;", "{{confirm_url}}"),
            muted_p("If you didn’t request this, simply ignore this message and you won’t hear from us again."),
        ]),
        "signoffHtml": "Warmly,<br><strong>{{sender_name}}</strong> &middot; Nook",
        "text": """Hi {{first_name}},

Someone (hopefully you) asked to hear when Nook—our simple, offline desktop vault for macOS and Windows—opens its private pilot and public release.

Confirm your email address here:
{{confirm_url}}

We send only quiet, useful updates—no spam, no weekly filler.

If you didn't request this, simply ignore this message and you won't hear from us again.

Warmly,
{{sender_name}} · Nook""",
    },
    {
        "id": "A1",
        "slug": "A1-waitlist-welcome",
        "sequence": "A — Pre-Launch & Waitlist",
        "kind": "marketing",
        "releaseGate": "pre-launch-safe",
        "trigger": "Immediately after opt-in confirmation (Day 0)",
        "segment": "Confirmed waitlist",
        "subjectA": "You’re on the Nook list — a calmer home for your secrets",
        "subjectB": "Welcome to Nook (no cloud account required)",
        "preheader": "Passwords, recovery codes and private notes, simply kept on your desk.",
        "badge": "WELCOME",
        "kicker": "A SIMPLER PLACE FOR YOUR SECRETS",
        "headlineHtml": "Your secrets, <em>simply kept.</em>",
        "bodyHtml": "".join([
            p("Hi {{first_name}},"),
            p("Thanks for joining the <strong>Nook</strong> list."),
            p(f"Most tools that hold passwords, recovery codes and API keys feel like sprawling enterprise dashboards—or end up scattered across plain-text sticky notes. We built Nook to feel quieter: a local encrypted vault in your macOS menu bar or Windows system tray that opens with one shortcut ({kbd('&#8997; Space')} on Mac, {kbd('Alt + Space')} on Windows)."),
            bullets([
                ("Offline-first local vaults:", "Your data stays in encrypted local files (Argon2id + AES-256-GCM)—no mandatory cloud account or remote server required."),
                ("Fast keyboard retrieval:", "Summon Nook over any app, search by title, folder or field label, copy the exact value or TOTP 2FA code, and drop straight back to your work."),
                ("Separate vaults, calm themes:", "Keep Personal, Work, Client and Travel vaults isolated, each with its own soft light or dark pastel palette."),
                ("Built for real notes too:", "Markdown preview, interactive checklists, encrypted file attachments and developer tools like local .env drift comparison."),
            ]),
            callout(
                "mint",
                "WHERE WE ARE RIGHT NOW",
                "Nook is currently finishing pre-release security hardening and review before inviting our first private pilot cohort. You’ll be among the first to know when trusted builds are ready."
            ),
            p("<strong>Quick question (10 seconds—just hit reply):</strong> what are you mainly hoping to keep in Nook—logins, API keys/.env configs, or private notes—and are you on macOS, Windows, or both?"),
            cta("Explore the fictional browser demo &rarr;", "{{demo_url}}", [("Read launch status", "{{site_url}}#availability")]),
        ]),
        "signoffHtml": "Warmly,<br><strong>{{sender_name}}</strong> &middot; Nook",
        "text": """Hi {{first_name}},

Thanks for joining the Nook list.

Most tools that hold passwords, recovery codes and API keys feel like sprawling enterprise dashboards—or end up scattered across plain-text sticky notes. We built Nook to feel quieter: a local encrypted vault in your macOS menu bar or Windows system tray that opens with one shortcut (Option+Space on Mac, Alt+Space on Windows).

What Nook is built around:
- Offline-first local vaults: Encrypted local files (Argon2id + AES-256-GCM)—no mandatory cloud account or remote server required.
- Fast keyboard retrieval: Summon Nook over any app, search by title, folder or field label, copy the exact value or TOTP 2FA code, and return straight to your work.
- Separate vaults, calm themes: Keep Personal, Work, Client and Travel vaults isolated, each with its own soft light or dark pastel palette.
- Built for real notes too: Markdown preview, interactive checklists, encrypted file attachments and developer tools like local .env drift comparison.

Where we are right now:
Nook is currently finishing pre-release security hardening and review before inviting our first private pilot cohort. You'll be among the first to know when trusted builds are ready.

Quick question (just hit reply): what are you mainly hoping to keep in Nook—logins, API keys/.env configs, or private notes—and are you on macOS, Windows, or both?

Explore the fictional browser demo:
{{demo_url}}

Read launch status:
{{site_url}}#availability

Warmly,
{{sender_name}} · Nook""",
    },
    {
        "id": "A2",
        "slug": "A2-honest-security",
        "sequence": "A — Pre-Launch & Waitlist",
        "kind": "marketing",
        "releaseGate": "pre-launch-safe",
        "trigger": "Day 3 after waitlist signup",
        "segment": "Confirmed waitlist",
        "subjectA": "Honest security: what Nook protects—and what it doesn’t promise",
        "subjectB": "Why Nook has no cloud account (and what that means for backups)",
        "preheader": "No buzzwords. Just clear local encryption and honest tradeoffs.",
        "badge": "SECURITY NOTES",
        "kicker": "PLAIN LANGUAGE OVER HYPE",
        "headlineHtml": "What Nook protects—and what it <em>won’t</em> overpromise.",
        "bodyHtml": "".join([
            p("Hi {{first_name}},"),
            p("Security apps love dramatic adjectives. Before you ever put an important password or note into Nook, we’d rather tell you plainly how it works—and where its limits are."),
            h2("What Nook is designed to do"),
            bullets([
                ("Strong local vault encryption (NOOKv3):", "Passphrase-protected vaults derive keys with RFC 9106 Argon2id and encrypt your data with AES-256-GCM. You can also require a separate keyfile kept independently from the vault."),
                ("Fail-closed saving:", "If a vault file changes unexpectedly on disk or cannot be verified, Nook pauses saving instead of silently overwriting your data—preserving versions so you can resolve conflicts safely."),
                ("Clear lock & clipboard hygiene:", "Deadline-based auto-lock, masked values by default, and clipboard clearing that verifies Nook’s copied value is still present before clearing."),
            ]),
            h2("What Nook intentionally does not promise"),
            bullets([
                ("No password-reset backdoor:", "Because there is no Nook server holding your keys, losing your master passphrase (or a required keyfile) means we cannot recover your vault. Keeping an independent, restore-tested backup matters."),
                ("Offline single-writer focus:", "Multi-device syncing is not presented as a supported workflow today. If a vault lives inside a synced folder, Nook surfaces unexpected disk changes as conflicts rather than guessing which edit won."),
                ("No host-OS magic:", "No desktop app can override a compromised machine, OS swap/pagefile behaviour, or clipboard history held by another program. We state those boundaries clearly in the app instead of pretending they don’t exist."),
            ]),
            callout(
                "lilac",
                "PRE-RELEASE REVIEW IN PROGRESS",
                "Security review, signed installers and clean-machine recovery drills are underway. We won’t open public downloads or ask anyone to rely on Nook for irreplaceable secrets until those gates pass."
            ),
            p("Have a question about the vault format, keyfiles, or threat model? Hit reply—I’m happy to walk through the details."),
        ]),
        "signoffHtml": "Best,<br><strong>{{sender_name}}</strong> &middot; Nook",
        "text": """Hi {{first_name}},

Security apps love dramatic adjectives. Before you ever put an important password or note into Nook, we'd rather tell you plainly how it works—and where its limits are.

What Nook is designed to do:
- Strong local vault encryption (NOOKv3): Passphrase-protected vaults derive keys with RFC 9106 Argon2id and encrypt your data with AES-256-GCM. You can also require a separate keyfile kept independently from the vault.
- Fail-closed saving: If a vault file changes unexpectedly on disk or cannot be verified, Nook pauses saving instead of silently overwriting your data—preserving versions so you can resolve conflicts safely.
- Clear lock & clipboard hygiene: Deadline-based auto-lock, masked values by default, and clipboard clearing that verifies Nook's copied value is still present before clearing.

What Nook intentionally does not promise:
- No password-reset backdoor: Because there is no Nook server holding your keys, losing your master passphrase (or a required keyfile) means we cannot recover your vault. Keeping an independent, restore-tested backup matters.
- Offline single-writer focus: Multi-device syncing is not presented as a supported workflow today. If a vault lives inside a synced folder, Nook surfaces unexpected disk changes as conflicts rather than guessing which edit won.
- No host-OS magic: No desktop app can override a compromised machine, OS swap/pagefile behaviour, or clipboard history held by another program. We state those boundaries clearly in the app instead of pretending they don't exist.

Pre-release review in progress:
Security review, signed installers and clean-machine recovery drills are underway. We won't open public downloads or ask anyone to rely on Nook for irreplaceable secrets until those gates pass.

Have a question about the vault format, keyfiles, or threat model? Hit reply—I'm happy to walk through the details.

Best,
{{sender_name}} · Nook""",
    },
    {
        "id": "A3",
        "slug": "A3-behind-the-design",
        "sequence": "A — Pre-Launch & Waitlist",
        "kind": "marketing",
        "releaseGate": "pre-launch-safe",
        "trigger": "Day 7 after waitlist signup",
        "segment": "Confirmed waitlist",
        "subjectA": "Good things take a little care (plus a peek at the Nook demo)",
        "subjectB": "Try the fictional Nook demo while we finish security review",
        "preheader": "See how finding a secret feels—without entering any real data.",
        "badge": "BEHIND THE BUILD",
        "kicker": "SIMPLE BY DESIGN",
        "headlineHtml": "One little place for the things you <em>don’t want to forget.</em>",
        "bodyHtml": "".join([
            p("Hi {{first_name}},"),
            p("When we designed Nook, we noticed how much friction sneaks into everyday credential lookups: opening a browser, unlocking a slow extension, hunting through nested menus, then losing track of the window you were actually working in."),
            p("So we stripped the daily loop down to three calm steps:"),
            bullets([
                ("01 / Keep:", "Put passwords, recovery codes, API keys and short runbook notes together in one encrypted desktop vault."),
                ("02 / Find:", "Press your hotkey, type a few characters, and see the exact item and field label before copying."),
                ("03 / Remember:", "Keep the small reminders, SSH targets and Markdown checklists right beside the credentials they belong to."),
            ]),
            callout(
                "butter",
                "TRY THE BROWSER DEMO (FICTIONAL DATA ONLY)",
                "You can explore the interactive concept demo on our site right now—try searching <strong>“email”</strong> or switching categories. It runs entirely with fictional placeholder items and never saves anything (please don’t type real secrets into it)."
            ),
            cta("Try the fictional demo &rarr;", "{{demo_url}}", [("Read the FAQ", "{{site_url}}#faq")]),
            p("Next up on our side: wrapping up clean-machine testing and code-signed release builds for our Private Pilot group."),
        ]),
        "signoffHtml": "Speak soon,<br><strong>{{sender_name}}</strong> &middot; Nook",
        "text": """Hi {{first_name}},

When we designed Nook, we noticed how much friction sneaks into everyday credential lookups: opening a browser, unlocking a slow extension, hunting through nested menus, then losing track of the window you were actually working in.

So we stripped the daily loop down to three calm steps:
- 01 / Keep: Put passwords, recovery codes, API keys and short runbook notes together in one encrypted desktop vault.
- 02 / Find: Press your hotkey, type a few characters, and see the exact item and field label before copying.
- 03 / Remember: Keep the small reminders, SSH targets and Markdown checklists right beside the credentials they belong to.

Try the browser demo (fictional data only):
You can explore the interactive concept demo on our site right now—try searching "email" or switching categories. It runs entirely with fictional placeholder items and never saves anything (please don't type real secrets into it).

Try the fictional demo:
{{demo_url}}

Read the FAQ:
{{site_url}}#faq

Next up on our side: wrapping up clean-machine testing and code-signed release builds for our Private Pilot group.

Speak soon,
{{sender_name}} · Nook""",
    },
    {
        "id": "A4",
        "slug": "A4-private-pilot-invite",
        "sequence": "A — Pre-Launch & Waitlist",
        "kind": "marketing",
        "releaseGate": "requires-pilot-gate",
        "trigger": "Manual cohort invite when Private Pilot opens",
        "segment": "Invited Pilot cohort",
        "subjectA": "Your Nook Private Pilot invite is ready",
        "subjectB": "Test-drive Nook (start with sample data first)",
        "preheader": "Download the pilot build, test a backup restore, and tell us what breaks.",
        "badge": "PRIVATE PILOT",
        "kicker": "INVITE-ONLY PILOT",
        "headlineHtml": "Your Nook <em>Private Pilot</em> build is ready.",
        "bodyHtml": "".join([
            p("Hi {{first_name}},"),
            p("You’re invited to test-drive the <strong>Nook Private Pilot</strong> for <strong>{{os_platform}}</strong>."),
            callout(
                "butter",
                "BEFORE YOU BEGIN",
                "Please start with <strong>synthetic or non-critical notes and credentials first</strong>, and run at least one encrypted backup-and-restore check before deciding whether to trust it with everyday secrets."
            ),
            cta("Download Nook Pilot &rarr;", "{{download_url}}", [("Verify SHA-256 checksums", "{{checksum_url}}"), ("Pilot Quick-Start Guide", "{{pilot_guide_url}}")]),
            h2("Three things to test in your first 10 minutes"),
            bullets([
                ("1. Summon, find & copy:", f"Press {kbd('&#8997; Space')} (Mac) or {kbd('Alt + Space')} (Windows), create a sample item with a secret field, lock Nook, unlock it, and copy the field back into another app."),
                ("2. Backup & restore drill:", "Export an encrypted .nookbackup to a separate folder and test restoring it so you can verify recovery works end-to-end on your machine."),
                ("3. Clarity & keyboard check:", "Notice anywhere a state—locked, unlocked, saved, read-only, or error—feels unclear or requires too many clicks."),
            ]),
            p("<strong>Sending feedback safely:</strong> hit reply or write to <a href=\"mailto:{{feedback_email}}\" class=\"accent-link\" style=\"color:#3e7655;\">{{feedback_email}}</a>. Please never include real passwords, tokens, or vault files—just your OS version and steps to reproduce."),
        ]),
        "signoffHtml": "Thank you for helping make Nook solid,<br><strong>{{sender_name}}</strong> &middot; Nook",
        "text": """Hi {{first_name}},

You're invited to test-drive the Nook Private Pilot for {{os_platform}}.

BEFORE YOU BEGIN:
Please start with synthetic or non-critical notes and credentials first, and run at least one encrypted backup-and-restore check before deciding whether to trust it with everyday secrets.

Download Nook Pilot:
{{download_url}}

Verify SHA-256 checksums:
{{checksum_url}}

Pilot Quick-Start Guide:
{{pilot_guide_url}}

Three things to test in your first 10 minutes:
1. Summon, find & copy: Press Option+Space (Mac) or Alt+Space (Windows), create a sample item with a secret field, lock Nook, unlock it, and copy the field back into another app.
2. Backup & restore drill: Export an encrypted .nookbackup to a separate folder and test restoring it so you can verify recovery works end-to-end on your machine.
3. Clarity & keyboard check: Notice anywhere a state—locked, unlocked, saved, read-only, or error—feels unclear or requires too many clicks.

Sending feedback safely:
Hit reply or write to {{feedback_email}}. Please never include real passwords, tokens, or vault files—just your OS version and steps to reproduce.

Thank you for helping make Nook solid,
{{sender_name}} · Nook""",
    },
    {
        "id": "B1",
        "slug": "B1-public-launch",
        "sequence": "B — Public Launch",
        "kind": "marketing",
        "releaseGate": "requires-public-release-gate",
        "trigger": "Launch Day broadcast",
        "segment": "All confirmed subscribers",
        "subjectA": "Meet Nook — your secrets, simply kept",
        "subjectB": "Nook is live for macOS & Windows (offline, keyboard-first)",
        "preheader": "Summon passwords, 2FA codes and private notes in one shortcut.",
        "badge": "LAUNCH DAY",
        "kicker": "NOW AVAILABLE",
        "headlineHtml": "Meet <em>nook.</em> — for macOS &amp; Windows.",
        "bodyHtml": "".join([
            p("Hi {{first_name}},"),
            p("<strong>Nook is officially live.</strong>"),
            p(f"Nook sits quietly in your macOS menu bar or Windows system tray until you need a password, recovery code, API token, or private note. Press {kbd('&#8997; Space')} or {kbd('Alt + Space')}, search in milliseconds, copy the exact value you need, and return straight to your work—with no mandatory cloud account and no browser bloat."),
            bullets([
                ("Cross-platform NOOKv3 vaults:", "Local RFC 9106 Argon2id + AES-256-GCM encryption (+ optional separate keyfile). The same encrypted vault format opens on macOS and Windows."),
                ("Isolated vaults & 9 pastel themes:", "Separate Personal, Work, Client and Travel vaults cleanly—each with its own Light or Dark pastel palette so you always know which vault is active."),
                ("2FA TOTP, Markdown & attachments:", "Live 6-digit rolling 2FA codes, QR 2FA import, interactive Markdown checklists, and encrypted certificates or files stored inside your vault."),
                ("Offline migration & safe recovery:", "Import from Bitwarden, 1Password, KeePass, or browsers locally, export encrypted .nookbackup files, and generate printable Emergency Recovery Sheets."),
            ]),
            callout("mint", "AVAILABILITY & PRICING", "{{pricing_summary}} — Signed downloads and verified SHA-256 checksums are published on our site."),
            cta("Download Nook &rarr;", "{{download_url}}", [("Verify SHA-256 checksums", "{{checksum_url}}"), ("Security & Privacy Overview", "{{security_policy_url}}")]),
            p("Thank you for waiting patiently while we took the extra care to ship Nook properly."),
        ]),
        "signoffHtml": "Warmly,<br><strong>{{sender_name}}</strong> &middot; Nook",
        "text": """Hi {{first_name}},

Nook is officially live.

Nook sits quietly in your macOS menu bar or Windows system tray until you need a password, recovery code, API token, or private note. Press Option+Space or Alt+Space, search in milliseconds, copy the exact value you need, and return straight to your work—with no mandatory cloud account and no browser bloat.

Highlights in Nook:
- Cross-platform NOOKv3 vaults: Local RFC 9106 Argon2id + AES-256-GCM encryption (+ optional separate keyfile). The same encrypted vault format opens on macOS and Windows.
- Isolated vaults & 9 pastel themes: Separate Personal, Work, Client and Travel vaults cleanly—each with its own Light or Dark pastel palette so you always know which vault is active.
- 2FA TOTP, Markdown & attachments: Live 6-digit rolling 2FA codes, QR 2FA import, interactive Markdown checklists, and encrypted certificates or files stored inside your vault.
- Offline migration & safe recovery: Import from Bitwarden, 1Password, KeePass, or browsers locally, export encrypted .nookbackup files, and generate printable Emergency Recovery Sheets.

Availability & pricing:
{{pricing_summary}} — Signed downloads and verified SHA-256 checksums are published on our site.

Download Nook:
{{download_url}}

Verify SHA-256 checksums:
{{checksum_url}}

Security & Privacy Overview:
{{security_policy_url}}

Thank you for waiting patiently while we took the extra care to ship Nook properly.

Warmly,
{{sender_name}} · Nook""",
    },
    {
        "id": "B2",
        "slug": "B2-developer-workflow",
        "sequence": "B — Public Launch",
        "kind": "marketing",
        "releaseGate": "requires-public-release-gate",
        "trigger": "Launch +3 days (skip if already downloaded)",
        "segment": "Waitlist & Developer segment",
        "subjectA": "Stop digging through old .env files for API keys",
        "subjectB": "Built for terminals, .env files, JWTs and SSH keys",
        "preheader": "Directory scanner, .env drift diff and local CLI secret runner.",
        "badge": "DEVELOPER WORKFLOW",
        "kicker": "BUILT FOR YOUR TERMINAL TOO",
        "headlineHtml": "Stop hunting through <em>old .env files.</em>",
        "bodyHtml": "".join([
            p("Hi {{first_name}},"),
            p("If your workday jumps between terminals, staging boxes, local .env configs and a dozen API dashboards, browser-first password managers usually get in your way."),
            p("Nook pairs a calm desktop UI with a focused local developer toolkit:"),
            bullets([
                ("Directory Secret Scanner:", f"Press {kbd('&#8984;&#8679;D')} / {kbd('Ctrl+Shift+D')} to scan a project folder for .env files, JSON/YAML/TOML configs, API tokens and private keys—skipping node_modules and .git—with a full preview before you import."),
                ("Local .env Drift Diff:", "Compare a local .env file against an organised Nook folder side-by-side to spot missing or changed keys and sync intentionally."),
                ("Built-in Dev Crypto Tools:", "Generate Ed25519 SSH keypairs straight into an encrypted note and inspect JWT headers and expiry claims completely offline."),
                ("Quick Launch Dock:", f"Pin dev servers, routers and staging hosts with colour tags and jump to them via {kbd('&#8984;1')}–{kbd('&#8984;9')} / {kbd('Ctrl+1')}–{kbd('Ctrl+9')}."),
                ("CLI Runner (nook-cli):", "Run commands with secrets injected directly into process environment variables instead of scattering plaintext files:"),
            ]),
            code_block([
                "nook-cli env my-project -- ./scripts/deploy.sh",
                "nook-cli totp github-prod"
            ]),
            p("Advanced tools stay neatly tucked away so everyday search, lock and copy never feels crowded."),
            cta("Download Nook for your workflow &rarr;", "{{download_url}}", [("CLI & Dev Toolkit Docs", "{{docs_url}}")]),
        ]),
        "signoffHtml": "Happy shipping,<br><strong>{{sender_name}}</strong> &middot; Nook",
        "text": """Hi {{first_name}},

If your workday jumps between terminals, staging boxes, local .env configs and a dozen API dashboards, browser-first password managers usually get in your way.

Nook pairs a calm desktop UI with a focused local developer toolkit:
- Directory Secret Scanner: Press Cmd+Shift+D / Ctrl+Shift+D to scan a project folder for .env files, JSON/YAML/TOML configs, API tokens and private keys—skipping node_modules and .git—with a full preview before you import.
- Local .env Drift Diff: Compare a local .env file against an organised Nook folder side-by-side to spot missing or changed keys and sync intentionally.
- Built-in Dev Crypto Tools: Generate Ed25519 SSH keypairs straight into an encrypted note and inspect JWT headers and expiry claims completely offline.
- Quick Launch Dock: Pin dev servers, routers and staging hosts with colour tags and jump to them via Cmd+1–9 / Ctrl+1–9.
- CLI Runner (nook-cli): Run commands with secrets injected directly into process environment variables:

  nook-cli env my-project -- ./scripts/deploy.sh
  nook-cli totp github-prod

Advanced tools stay neatly tucked away so everyday search, lock and copy never feels crowded.

Download Nook for your workflow:
{{download_url}}

CLI & Dev Toolkit Docs:
{{docs_url}}

Happy shipping,
{{sender_name}} · Nook""",
    },
    {
        "id": "B3",
        "slug": "B3-offline-migration",
        "sequence": "B — Public Launch",
        "kind": "marketing",
        "releaseGate": "requires-public-release-gate",
        "trigger": "Launch +6 days (skip if already downloaded)",
        "segment": "Waitlist & Switchers segment",
        "subjectA": "Move from 1Password, Bitwarden or KeePass—100% offline",
        "subjectB": "Switch vaults in 3 minutes (and verify your backup works)",
        "preheader": "Offline CSV/JSON/XML/.1pux import + printable recovery sheets.",
        "badge": "MIGRATION GUIDE",
        "kicker": "SWITCH WITHOUT UPLOADING",
        "headlineHtml": "Bring your vault over—<em>completely offline.</em>",
        "bodyHtml": "".join([
            p("Hi {{first_name}},"),
            p("Moving your logins and secrets to a calmer tool shouldn’t mean uploading an unencrypted export to someone else’s web importer."),
            p("Nook parses exports directly on your own computer from:"),
            bullets([
                ("Bitwarden:", "JSON and CSV exports."),
                ("1Password:", "CSV and .1pux archives."),
                ("KeePass 2.x:", "XML exports."),
                ("Browsers:", "Chrome, Edge and Firefox CSV exports."),
            ]),
            p("Before committing anything, Nook previews what it found—preserving TOTP 2FA seeds and skipping duplicates cleanly—and leaves your original export file untouched until you’re ready to securely remove it."),
            callout(
                "mint",
                "STEP 2: VERIFY YOUR RECOVERY PLAN",
                "Right after importing, export an encrypted <strong>.nookbackup</strong> to a separate drive and run a quick restore check. You can also generate an offline printable <strong>Emergency Recovery Sheet</strong> (HTML with inline 2FA QR codes—clearly flagged as unencrypted output so you print it, file it safely offline, and delete the temporary HTML)."
            ),
            cta("Download Nook &amp; import offline &rarr;", "{{download_url}}", [("Step-by-step migration guide", "{{docs_url}}")]),
        ]),
        "signoffHtml": "Best,<br><strong>{{sender_name}}</strong> &middot; Nook",
        "text": """Hi {{first_name}},

Moving your logins and secrets to a calmer tool shouldn't mean uploading an unencrypted export to someone else's web importer.

Nook parses exports directly on your own computer from:
- Bitwarden: JSON and CSV exports.
- 1Password: CSV and .1pux archives.
- KeePass 2.x: XML exports.
- Browsers: Chrome, Edge and Firefox CSV exports.

Before committing anything, Nook previews what it found—preserving TOTP 2FA seeds and skipping duplicates cleanly—and leaves your original export file untouched until you're ready to remove it.

STEP 2: VERIFY YOUR RECOVERY PLAN
Right after importing, export an encrypted .nookbackup to a separate drive and run a quick restore check. You can also generate an offline printable Emergency Recovery Sheet (HTML with inline 2FA QR codes—clearly flagged as unencrypted output so you print it, file it safely offline, and delete the temporary HTML).

Download Nook & import offline:
{{download_url}}

Step-by-step migration guide:
{{docs_url}}

Best,
{{sender_name}} · Nook""",
    },
    {
        "id": "C1",
        "slug": "C1-onboarding-day0",
        "sequence": "C — Post-Download Onboarding",
        "kind": "marketing",
        "releaseGate": "requires-public-release-gate",
        "trigger": "Day 0 — Immediately after download",
        "segment": "New downloaders",
        "subjectA": "Your first 2 minutes with Nook",
        "subjectB": "Start here: 3 steps to lock in your Nook vault",
        "preheader": "Set your shortcut, pick your protection mode, and restore-test a backup.",
        "badge": "GETTING STARTED",
        "kicker": "DAY 0 · FIRST 2 MINUTES",
        "headlineHtml": "Welcome to <em>nook.</em> — three quick steps.",
        "bodyHtml": "".join([
            p("Hi {{first_name}},"),
            p("Thanks for downloading Nook. Spending two minutes on these three steps now will make everyday lookups effortless—and protect you against accidental lockouts later."),
            bullets([
                ("1. Test your global shortcut:", f"Press {kbd('&#8997; Space')} on macOS or {kbd('Alt + Space')} on Windows from any app to summon Nook. Press {kbd('Esc')} to tuck it away and return focus to your previous window."),
                ("2. Choose the right protection mode:", "A <strong>Master Passphrase (NOOKv3 Argon2id)</strong> vault moves cleanly between macOS and Windows—choose a strong passphrase you won’t lose, because Nook cannot reset it. Device-bound Keychain (Mac) or DPAPI (Windows) modes are convenient on one computer, but stay tied to that device/user account."),
                ("3. Create and test one backup today:", "Before storing irreplaceable secrets, export an encrypted .nookbackup to a separate drive or folder and run a non-destructive restore test to be 100% sure your recovery works."),
            ]),
            callout(
                "mint",
                "CLIPBOARD CARE",
                "When you copy a secret field, Nook clears your clipboard automatically after your configured timeout—checking first that you haven’t copied something newer in the meantime. (Keep in mind that OS clipboard history or third-party clipboard managers can still retain copies independently.)"
            ),
            cta("Read the backup &amp; recovery guide &rarr;", "{{docs_url}}"),
            p("Hit a snag during setup? Just reply to this email—real humans read it."),
        ]),
        "signoffHtml": "Warmly,<br><strong>{{sender_name}}</strong> &middot; Nook",
        "text": """Hi {{first_name}},

Thanks for downloading Nook. Spending two minutes on these three steps now will make everyday lookups effortless—and protect you against accidental lockouts later.

1. Test your global shortcut:
Press Option+Space on macOS or Alt+Space on Windows from any app to summon Nook. Press Esc to tuck it away and return focus to your previous window.

2. Choose the right protection mode:
A Master Passphrase (NOOKv3 Argon2id) vault moves cleanly between macOS and Windows—choose a strong passphrase you won't lose, because Nook cannot reset it. Device-bound Keychain (Mac) or DPAPI (Windows) modes are convenient on one computer, but stay tied to that device/user account.

3. Create and test one backup today:
Before storing irreplaceable secrets, export an encrypted .nookbackup to a separate drive or folder and run a non-destructive restore test to be 100% sure your recovery works.

CLIPBOARD CARE:
When you copy a secret field, Nook clears your clipboard automatically after your configured timeout—checking first that you haven't copied something newer in the meantime. (Keep in mind that OS clipboard history or third-party clipboard managers can still retain copies independently.)

Read the backup & recovery guide:
{{docs_url}}

Hit a snag during setup? Just reply to this email—real humans read it.

Warmly,
{{sender_name}} · Nook""",
    },
    {
        "id": "C2",
        "slug": "C2-onboarding-day2-vaults",
        "sequence": "C — Post-Download Onboarding",
        "kind": "marketing",
        "releaseGate": "requires-public-release-gate",
        "trigger": "Day 2 after download",
        "segment": "New downloaders",
        "subjectA": "Keep Personal, Work and Travel vaults cleanly separated",
        "subjectB": "Colour-code your vaults so you always know which one is open",
        "preheader": "Isolated .nook vaults, 9 pastel themes and interactive Markdown checklists.",
        "badge": "TIP 01 · ORGANISE",
        "kicker": "DAY 2 · CALM ORGANISATION",
        "headlineHtml": "One click to switch vaults—and <em>know at a glance.</em>",
        "bodyHtml": "".join([
            p("Hi {{first_name}},"),
            p("One of the fastest ways to make Nook feel genuinely calm is splitting your items into separate encrypted vaults—and pinning a distinct pastel palette to each one."),
            p("Open the top-bar vault selector to create or switch isolated vaults:"),
            bullets([
                ("Personal:", "Pair with <em>Sakura Blush</em> or <em>Buttercream</em> for everyday logins and recovery codes."),
                ("Work / Production:", "Pair with <em>Espresso Matcha</em> or <em>Midnight Sakura</em> so high-stakes credentials look unmistakably different."),
                ("Client or Project:", "Keep contract credentials isolated in their own .nook file you can archive when a project wraps."),
                ("Travel:", "Use <strong>Travel Vault Export</strong> in Settings to create a filtered vault containing only the specific folders you actually need on the road."),
            ]),
            callout(
                "lilac",
                "TURN NOTES INTO INTERACTIVE RUNBOOKS",
                "Click <strong>Preview</strong> inside any note to render Markdown headings, fenced code blocks (with 1-click Copy), and clickable <strong>- [ ]</strong> checklists—handy for server setups, renewal checklists, or emergency procedures. You can also attach encrypted files (.pem, .p12, .ovpn, PDFs up to 5 MB) right inside a note."
            ),
            p("Which theme did you land on first? Reply and tell us your favourite."),
        ]),
        "signoffHtml": "Enjoy the calm,<br><strong>{{sender_name}}</strong> &middot; Nook",
        "text": """Hi {{first_name}},

One of the fastest ways to make Nook feel genuinely calm is splitting your items into separate encrypted vaults—and pinning a distinct pastel palette to each one.

Open the top-bar vault selector to create or switch isolated vaults:
- Personal: Pair with Sakura Blush or Buttercream for everyday logins and recovery codes.
- Work / Production: Pair with Espresso Matcha or Midnight Sakura so high-stakes credentials look unmistakably different.
- Client or Project: Keep contract credentials isolated in their own .nook file you can archive when a project wraps.
- Travel: Use Travel Vault Export in Settings to create a filtered vault containing only the specific folders you actually need on the road.

TURN NOTES INTO INTERACTIVE RUNBOOKS:
Click Preview inside any note to render Markdown headings, fenced code blocks (with 1-click Copy), and clickable - [ ] checklists—handy for server setups, renewal checklists, or emergency procedures. You can also attach encrypted files (.pem, .p12, .ovpn, PDFs up to 5 MB) right inside a note.

Which theme did you land on first? Reply and tell us your favourite.

Enjoy the calm,
{{sender_name}} · Nook""",
    },
    {
        "id": "C3",
        "slug": "C3-onboarding-day5-shortcuts",
        "sequence": "C — Post-Download Onboarding",
        "kind": "marketing",
        "releaseGate": "requires-public-release-gate",
        "trigger": "Day 5 after download",
        "segment": "New downloaders",
        "subjectA": "4 shortcuts that make Nook feel instantaneous",
        "subjectB": "Audit weak secrets, expiring tokens and 2FA codes locally",
        "preheader": "Keyboard flow, QR 2FA import, Security Health and 30-day Trash.",
        "badge": "TIP 02 · SPEED & HYGIENE",
        "kicker": "DAY 5 · KEYBOARD FLOW",
        "headlineHtml": "Find a secret. <em>That’s it.</em>",
        "bodyHtml": "".join([
            p("Hi {{first_name}},"),
            p("Once you’ve added a handful of notes and credentials, four small habits make Nook feel almost invisible:"),
            bullets([
                ("1. Drive everything from the keyboard:", f"{kbd('&#8984;F')} / {kbd('Ctrl+F')} focuses search, {kbd('&#8984;N')} / {kbd('Ctrl+N')} creates a note, {kbd('&#8984;L')} / {kbd('Ctrl+L')} locks immediately, and {kbd('Esc')} steps back out of overlays, search, and the panel."),
                ("2. Import 2FA in two seconds:", "Click <strong>QR 2FA</strong> inside any note to decode an otpauth:// QR code from a clipboard image or screenshot file, then copy rolling 6-digit TOTP codes anytime."),
                ("3. Check your Security Health locally:", "Open the shield dashboard to spot reused passwords, weak entries, logins without 2FA and expiring tokens—computed locally on your machine. (The optional k-Anonymity breach check only runs if you explicitly click it.)"),
                ("4. Recover mistakes calmly:", "Need an earlier version of a note? Open the revision history menu in the note header, or restore soft-deleted items from the 30-day Trash bin."),
            ]),
            cta("See all shortcuts &amp; features &rarr;", "{{docs_url}}"),
            p("Is there a shortcut or everyday task in Nook that still takes one step too many? Reply and let us know."),
        ]),
        "signoffHtml": "Best,<br><strong>{{sender_name}}</strong> &middot; Nook",
        "text": """Hi {{first_name}},

Once you've added a handful of notes and credentials, four small habits make Nook feel almost invisible:

1. Drive everything from the keyboard:
Cmd+F / Ctrl+F focuses search, Cmd+N / Ctrl+N creates a note, Cmd+L / Ctrl+L locks immediately, and Esc steps back out of overlays, search, and the panel.

2. Import 2FA in two seconds:
Click QR 2FA inside any note to decode an otpauth:// QR code from a clipboard image or screenshot file, then copy rolling 6-digit TOTP codes anytime.

3. Check your Security Health locally:
Open the shield dashboard to spot reused passwords, weak entries, logins without 2FA and expiring tokens—computed locally on your machine. (The optional k-Anonymity breach check only runs if you explicitly click it.)

4. Recover mistakes calmly:
Need an earlier version of a note? Open the revision history menu in the note header, or restore soft-deleted items from the 30-day Trash bin.

See all shortcuts & features:
{{docs_url}}

Is there a shortcut or everyday task in Nook that still takes one step too many? Reply and let us know.

Best,
{{sender_name}} · Nook""",
    },
    {
        "id": "C4",
        "slug": "C4-onboarding-day10-portable",
        "sequence": "C — Post-Download Onboarding",
        "kind": "marketing",
        "releaseGate": "requires-public-release-gate",
        "trigger": "Day 10 after download",
        "segment": "New downloaders & Portable users",
        "subjectA": "Take Nook on a USB drive (with --readonly & Safe Eject)",
        "subjectB": "Running Nook Portable on the road—and honest host limits",
        "preheader": "Self-contained .\\NookData\\, enforced read-only mode and opt-in CLI.",
        "badge": "TIP 03 · PORTABLE & CLI",
        "kicker": "DAY 10 · PORTABLE EDITION",
        "headlineHtml": "Carrying Nook on a USB drive—<em>safely and honestly.</em>",
        "bodyHtml": "".join([
            p("Hi {{first_name}},"),
            p("If you move between workstations and want your vault self-contained next to the app—without writing into "
              + code_inline("%LOCALAPPDATA%")
              + " or the Windows Registry—<strong>Nook Portable</strong> keeps everything inside an adjacent "
              + code_inline(".\\NookData\\")
              + " folder using the exact same cross-platform NOOKv3 format."),
            bullets([
                ("Immutable --readonly mode:", f"Launch with {code_inline('--readonly')} when you only need to view or copy a secret. Nook blocks vault writes, creation, imports, exports and settings saves at the storage layer for the entire session."),
                ("Fail-closed Safe Eject:", "Clicking <strong>Eject</strong> flushes pending edits, clears session keys and clipboard, and rejects OS query-removal if unsaved edits cannot be written—preventing silent data loss before unplugging."),
                ("Opt-in local CLI agent:", f"Off by default. Enable it only on a trusted computer when you want {code_inline('nook-portable-cli.exe')} to reuse your unlocked session until lock, or pass {code_inline('--no-agent')} to unlock directly per command."),
            ]),
            callout(
                "butter",
                "HONEST HOST LIMITATIONS",
                "Read-only mode restricts Nook’s own writes to your vault workspace, but no desktop program can guarantee that a host operating system, swap file, clipboard history, or untrusted machine leaves no traces behind. On less-trusted hosts, prefer a minimal <strong>Travel Vault</strong> containing only the credentials you actually need."
            ),
            cta("Read Portable &amp; CLI documentation &rarr;", "{{docs_url}}"),
        ]),
        "signoffHtml": "Stay safe out there,<br><strong>{{sender_name}}</strong> &middot; Nook",
        "text": """Hi {{first_name}},

If you move between workstations and want your vault self-contained next to the app—without writing into %LOCALAPPDATA% or the Windows Registry—Nook Portable keeps everything inside an adjacent .\\NookData\\ folder using the exact same cross-platform NOOKv3 format.

Key safeguards in Nook Portable:
- Immutable --readonly mode: Launch with --readonly when you only need to view or copy a secret. Nook blocks vault writes, creation, imports, exports and settings saves at the storage layer for the entire session.
- Fail-closed Safe Eject: Clicking Eject flushes pending edits, clears session keys and clipboard, and rejects OS query-removal if unsaved edits cannot be written—preventing silent data loss before unplugging.
- Opt-in local CLI agent: Off by default. Enable it only on a trusted computer when you want nook-portable-cli.exe to reuse your unlocked session until lock, or pass --no-agent to unlock directly per command.

HONEST HOST LIMITATIONS:
Read-only mode restricts Nook's own writes to your vault workspace, but no desktop program can guarantee that a host operating system, swap file, clipboard history, or untrusted machine leaves no traces behind. On less-trusted hosts, prefer a minimal Travel Vault containing only the credentials you actually need.

Read Portable & CLI documentation:
{{docs_url}}

Stay safe out there,
{{sender_name}} · Nook""",
    },
    {
        "id": "D1",
        "slug": "D1-reengagement",
        "sequence": "D — Lifecycle & Retention",
        "kind": "marketing",
        "releaseGate": "requires-public-release-gate",
        "trigger": "30 days after launch with no download click",
        "segment": "Inactive waitlist subscribers",
        "subjectA": "Still digging through sticky notes and .env files?",
        "subjectB": "A quick check-in from Nook",
        "preheader": "If Nook wasn’t quite right yet, reply with what was missing.",
        "badge": "CHECK-IN",
        "kicker": "QUIET CHECK-IN",
        "headlineHtml": "Still looking for a <em>calmer</em> vault?",
        "bodyHtml": "".join([
            p("Hi {{first_name}},"),
            p("A few weeks ago you checked out <strong>Nook</strong>—our offline-first desktop vault for passwords, recovery codes, API keys and private notes."),
            p("If life got busy and you haven’t had a moment to try it yet, the latest signed release for macOS and Windows is right here:"),
            cta("Download the latest Nook release &rarr;", "{{download_url}}", [("Verify SHA-256 checksums", "{{checksum_url}}")]),
            p("And if you <em>did</em> try Nook and decided it wasn’t for you, a one-sentence reply would mean a lot: was there a missing feature, a platform quirk, or just not the right timing? Honest feedback directly guides what we work on next."),
            muted_p("No pressure at all—if you’d rather not get product emails from us, there’s a one-click unsubscribe link at the bottom of this message."),
        ]),
        "signoffHtml": "Warmly,<br><strong>{{sender_name}}</strong> &middot; Nook",
        "text": """Hi {{first_name}},

A few weeks ago you checked out Nook—our offline-first desktop vault for passwords, recovery codes, API keys and private notes.

If life got busy and you haven't had a moment to try it yet, the latest signed release for macOS and Windows is right here:
{{download_url}}

Verify SHA-256 checksums:
{{checksum_url}}

And if you did try Nook and decided it wasn't for you, a one-sentence reply would mean a lot: was there a missing feature, a platform quirk, or just not the right timing? Honest feedback directly guides what we work on next.

No pressure at all—if you'd rather not get product emails from us, there's a one-click unsubscribe link below.

Warmly,
{{sender_name}} · Nook""",
    },
    {
        "id": "D2",
        "slug": "D2-release-changelog",
        "sequence": "D — Lifecycle & Retention",
        "kind": "marketing",
        "releaseGate": "requires-public-release-gate",
        "trigger": "Manual broadcast on each verified release",
        "segment": "All active users & subscribers",
        "subjectA": "Nook {{version}} — {{headline_improvement}}",
        "subjectB": "What’s new in Nook {{version}}",
        "preheader": "Verified downloads, SHA-256 checksums and upgrade notes inside.",
        "badge": "RELEASE {{version}}",
        "kicker": "RELEASE NOTES",
        "headlineHtml": "Nook {{version}}: <em>{{headline_improvement}}</em>",
        "bodyHtml": "".join([
            p("Hi {{first_name}},"),
            p("<strong>Nook {{version}}</strong> is now available for <strong>{{supported_platforms}}</strong>."),
            h2("What’s new &amp; improved"),
            bullets([
                ("{{feature_1_title}}:", "{{feature_1_body}}"),
                ("{{feature_2_title}}:", "{{feature_2_body}}"),
                ("{{security_fix_title}}:", "{{security_fix_body}}"),
            ]),
            callout(
                "mint",
                "UPGRADE &amp; COMPATIBILITY NOTES",
                "{{compatibility_note}}<br>As a good habit before any upgrade, make sure you have a current, restore-tested <strong>.nookbackup</strong> stored separately."
            ),
            cta("Download Nook {{version}} &rarr;", "{{download_url}}", [("Full release notes", "{{release_notes_url}}"), ("Verify SHA-256 checksums", "{{checksum_url}}")]),
            p("Spot anything unexpected after updating? Hit reply or write to <a href=\"mailto:{{feedback_email}}\" class=\"accent-link\" style=\"color:#3e7655;\">{{feedback_email}}</a> (without including vault contents or credentials)."),
        ]),
        "signoffHtml": "Thanks for using Nook,<br><strong>{{sender_name}}</strong> &middot; Nook",
        "text": """Hi {{first_name}},

Nook {{version}} is now available for {{supported_platforms}}.

What's new & improved:
- {{feature_1_title}}: {{feature_1_body}}
- {{feature_2_title}}: {{feature_2_body}}
- {{security_fix_title}}: {{security_fix_body}}

UPGRADE & COMPATIBILITY NOTES:
{{compatibility_note}}
As a good habit before any upgrade, make sure you have a current, restore-tested .nookbackup stored separately.

Download Nook {{version}}:
{{download_url}}

Full release notes:
{{release_notes_url}}

Verify SHA-256 checksums:
{{checksum_url}}

Spot anything unexpected after updating? Hit reply or write to {{feedback_email}} (without including vault contents or credentials).

Thanks for using Nook,
{{sender_name}} · Nook""",
    },
    {
        "id": "T1",
        "slug": "T1-download-verification",
        "sequence": "Transactional",
        "kind": "transactional",
        "releaseGate": "requires-public-release-gate",
        "trigger": "Immediately on download / license fulfillment",
        "segment": "Downloaders / Buyers",
        "subjectA": "Your Nook download & verification checklist",
        "subjectB": "Verify your Nook installer (SHA-256 guide)",
        "preheader": "Direct download link, SHA-256 check commands and first-backup reminder.",
        "badge": "DOWNLOAD & VERIFY",
        "kicker": "VERIFIED RELEASE",
        "headlineHtml": "Your Nook download is <em>ready to verify.</em>",
        "bodyHtml": "".join([
            p("Hi {{first_name}},"),
            p("Here are your direct links for <strong>Nook {{version}}</strong> ({{os_platform}}), along with the quick verification check we recommend before opening any security tool for the first time."),
            cta("Download Nook {{version}} &rarr;", "{{download_url}}", [("Published SHA-256 checksums", "{{checksum_url}}"), ("Documentation", "{{docs_url}}")]),
            h2("Verify your download in 10 seconds"),
            code_block([
                "# macOS (Terminal)",
                "shasum -a 256 /path/to/Nook-{{version}}.dmg",
                "",
                "# Windows (PowerShell)",
                "Get-FileHash .\\Nook-Setup-{{version}}.exe -Algorithm SHA256"
            ]),
            p("Compare the output against the published checksums at <a href=\"{{checksum_url}}\" class=\"accent-link\" style=\"color:#3e7655;\">{{checksum_url}}</a>, and confirm your OS shows a valid developer signature before running the installer."),
            callout(
                "mint",
                "FIRST-RUN REMINDER",
                "Nook stores your vault locally and cannot reset a lost master passphrase or keyfile. After creating your first vault, export an encrypted <strong>.nookbackup</strong> and run a quick restore test."
            ),
            p("Questions or installation trouble? Reply to this email or contact <a href=\"mailto:{{feedback_email}}\" class=\"accent-link\" style=\"color:#3e7655;\">{{feedback_email}}</a>."),
        ]),
        "signoffHtml": "Thank you,<br><strong>{{sender_name}}</strong> &middot; Nook",
        "text": """Hi {{first_name}},

Here are your direct links for Nook {{version}} ({{os_platform}}), along with the quick verification check we recommend before opening any security tool for the first time.

Download Nook {{version}}:
{{download_url}}

Published SHA-256 checksums:
{{checksum_url}}

Documentation:
{{docs_url}}

Verify your download in 10 seconds:
  # macOS (Terminal)
  shasum -a 256 /path/to/Nook-{{version}}.dmg

  # Windows (PowerShell)
  Get-FileHash .\\Nook-Setup-{{version}}.exe -Algorithm SHA256

Compare the output against the published checksums and confirm your OS shows a valid developer signature before running the installer.

FIRST-RUN REMINDER:
Nook stores your vault locally and cannot reset a lost master passphrase or keyfile. After creating your first vault, export an encrypted .nookbackup and run a quick restore test.

Questions or installation trouble? Reply to this email or contact {{feedback_email}}.

Thank you,
{{sender_name}} · Nook""",
    },
]


def wrap_plain_text(body: str, kind: str) -> str:
    wrapped_lines: list[str] = []
    for raw in body.strip().splitlines():
        if not raw or raw.startswith("  ") or raw.startswith("{{") or raw.startswith("http"):
            wrapped_lines.append(raw)
        elif raw.startswith("- "):
            wrapped_lines.append(
                textwrap.fill(raw, width=74, subsequent_indent="  ", break_long_words=False, break_on_hyphens=False)
            )
        else:
            wrapped_lines.append(
                textwrap.fill(raw, width=74, break_long_words=False, break_on_hyphens=False)
            )
    footer = (
        "\n\n---\nnook. — Your secrets, simply kept.\n"
        + (
            "You received this transactional email because you requested confirmation or a Nook download.\n"
            "Support: {{feedback_email}} · {{site_url}}\n{{postal_address}}\n"
            if kind == "transactional"
            else "You received this email because you signed up for Nook updates.\n"
            "Unsubscribe: {{unsubscribe_url}} · Privacy & Security: {{security_policy_url}}\n"
            "{{postal_address}}\n"
        )
    )
    return "\n".join(wrapped_lines) + footer


def render_html(item: dict) -> str:
    if item["kind"] == "transactional":
        reason = "You received this transactional email because you requested confirmation or a Nook download."
        links = (
            '<a href="{{site_url}}" class="accent-link" style="color:#3e7655;text-decoration:underline;">Website</a>'
            ' &nbsp;&middot;&nbsp; '
            '<a href="mailto:{{feedback_email}}" class="accent-link" style="color:#3e7655;text-decoration:underline;">Support</a>'
        )
    else:
        reason = "You received this email because you signed up for updates from Nook."
        links = (
            '<a href="{{unsubscribe_url}}" class="accent-link" style="color:#3e7655;text-decoration:underline;">Unsubscribe</a>'
            ' &nbsp;&middot;&nbsp; '
            '<a href="{{security_policy_url}}" class="accent-link" style="color:#3e7655;text-decoration:underline;">Security &amp; Privacy</a>'
            ' &nbsp;&middot;&nbsp; '
            '<a href="{{site_url}}" class="accent-link" style="color:#3e7655;text-decoration:underline;">Website</a>'
        )

    out = BASE_TEMPLATE
    replacements = {
        "{{EMAIL_SUBJECT}}": html.escape(item["subjectA"]),
        "{{EMAIL_PREHEADER}}": html.escape(item["preheader"]),
        "{{EMAIL_BADGE}}": html.escape(item["badge"]),
        "{{EMAIL_KICKER}}": html.escape(item["kicker"]),
        "{{EMAIL_HEADLINE_HTML}}": item["headlineHtml"],
        "{{EMAIL_BODY_HTML}}": item["bodyHtml"],
        "{{EMAIL_SIGNOFF_HTML}}": item["signoffHtml"],
        "{{EMAIL_FOOTER_REASON}}": reason,
        "{{EMAIL_FOOTER_LINKS}}": links,
    }
    for token, value in replacements.items():
        out = out.replace(token, value)
    return out


def validate_email(item: dict, rendered_html: str, rendered_txt: str) -> None:
    combined = f"{item['subjectA']}\n{item['subjectB']}\n{item['preheader']}\n{rendered_html}\n{rendered_txt}".lower()
    for phrase in BANNED_PHRASES:
        if phrase in combined:
            raise AssertionError(f"Compliance failure in {item['id']}: banned phrase {phrase!r} found")

    if "{{EMAIL_" in rendered_html:
        raise AssertionError(f"Unreplaced template slot in {item['id']}")

    if item["kind"] == "marketing":
        for req in ("{{unsubscribe_url}}", "{{postal_address}}"):
            if req not in rendered_html or req not in rendered_txt:
                raise AssertionError(f"Missing required compliance token {req} in {item['id']}")
    else:
        if "{{postal_address}}" not in rendered_html or "{{postal_address}}" not in rendered_txt:
            raise AssertionError(f"Missing postal address token in transactional email {item['id']}")

    # Ensure balanced basic tags
    if rendered_html.count("<html") != 1 or rendered_html.count("</html>") != 1:
        raise AssertionError(f"Malformed HTML root in {item['id']}")


def build_preview_page(preview_entries: list[dict]) -> str:
    data_json = json.dumps(preview_entries, ensure_ascii=False).replace("</", "<\\/")
    return f"""<!doctype html>
<html lang="en">
<head>
  <meta charset="utf-8">
  <meta name="viewport" content="width=device-width, initial-scale=1">
  <title>Nook Email Campaign Preview</title>
  <style>
    * {{ box-sizing: border-box; }}
    body {{ margin: 0; font-family: -apple-system, BlinkMacSystemFont, 'Segoe UI', sans-serif; background: #f8faf6; color: #24352c; display: flex; height: 100vh; overflow: hidden; }}
    aside {{ width: 320px; border-right: 1px solid #dfe9df; background: #ffffff; display: flex; flex-direction: column; }}
    .aside-head {{ padding: 18px 20px; border-bottom: 1px solid #dfe9df; }}
    .aside-head h1 {{ margin: 0; font-size: 18px; letter-spacing: -0.02em; }}
    .aside-head h1 span {{ color: #3e7655; }}
    .aside-head p {{ margin: 4px 0 0; font-size: 12px; color: #68786c; }}
    .list {{ overflow-y: auto; flex: 1; padding: 10px; }}
    .item {{ width: 100%; text-align: left; border: 1px solid transparent; background: transparent; border-radius: 10px; padding: 10px 12px; margin-bottom: 4px; cursor: pointer; }}
    .item:hover {{ background: #f8faf6; }}
    .item.active {{ background: #edf6ef; border-color: #cbdacf; }}
    .item-top {{ display: flex; justify-content: space-between; font-size: 11px; color: #3e7655; font-family: ui-monospace, monospace; font-weight: 600; }}
    .item-title {{ display: block; font-size: 13.5px; font-weight: 600; color: #24352c; margin-top: 3px; }}
    .item-meta {{ display: block; font-size: 11.5px; color: #68786c; margin-top: 2px; }}
    main {{ flex: 1; display: flex; flex-direction: column; overflow: hidden; }}
    .bar {{ background: #ffffff; border-bottom: 1px solid #dfe9df; padding: 14px 22px; display: flex; flex-wrap: wrap; gap: 12px; align-items: center; justify-content: space-between; }}
    .meta-box {{ min-width: 240px; flex: 1; }}
    .meta-box strong {{ display: block; font-size: 14px; }}
    .meta-box small {{ display: block; font-size: 12px; color: #68786c; margin-top: 2px; }}
    .controls {{ display: flex; gap: 6px; }}
    .controls button {{ border: 1px solid #cbdacf; background: #ffffff; color: #24352c; border-radius: 999px; padding: 6px 12px; font-size: 12px; font-weight: 600; cursor: pointer; }}
    .controls button.active {{ background: #3e7655; color: #ffffff; border-color: #3e7655; }}
    .stage {{ flex: 1; overflow: auto; padding: 20px; display: flex; justify-content: center; background: #edf2ec; }}
    iframe {{ border: 1px solid #dfe9df; border-radius: 12px; background: #f8faf6; width: 660px; height: calc(100vh - 140px); transition: width 0.2s ease; }}
    iframe.mobile {{ width: 390px; }}
    pre {{ margin: 0; width: 660px; max-width: 100%; background: #ffffff; border: 1px solid #dfe9df; border-radius: 12px; padding: 24px; font-family: ui-monospace, SFMono-Regular, Consolas, monospace; font-size: 13px; line-height: 1.6; white-space: pre-wrap; overflow: auto; }}
    .gate-pill {{ display: inline-block; padding: 1px 7px; border-radius: 999px; font-size: 10px; background: #fbf7e4; color: #68591c; border: 1px solid #e6ddb2; }}
    .gate-pill.ok {{ background: #edf6ef; color: #2b5c3f; border-color: #cbdacf; }}
  </style>
</head>
<body>
  <aside>
    <div class="aside-head">
      <h1>nook<span>.</span> email suite</h1>
      <p>15 emails &middot; HTML &amp; plain-text preview</p>
    </div>
    <div class="list" id="list"></div>
  </aside>
  <main>
    <div class="bar">
      <div class="meta-box">
        <strong id="subjA"></strong>
        <small id="subjB"></small>
        <small id="pre"></small>
      </div>
      <div class="controls">
        <button id="btnHtml" class="active" type="button">HTML</button>
        <button id="btnText" type="button">Plain Text</button>
        <button id="btnDesktop" class="active" type="button">Desktop</button>
        <button id="btnMobile" type="button">Mobile</button>
      </div>
    </div>
    <div class="stage">
      <iframe id="frame" title="Email HTML preview"></iframe>
      <pre id="plain" hidden></pre>
    </div>
  </main>
  <script>
    const emails = {data_json};
    let current = 0, mode = 'html', width = 'desktop';
    const listEl = document.getElementById('list');
    const frame = document.getElementById('frame');
    const plain = document.getElementById('plain');

    function renderList() {{
      listEl.innerHTML = emails.map((e, i) => `
        <button class="item ${{i === current ? 'active' : ''}}" data-i="${{i}}" type="button">
          <span class="item-top">
            <span>${{e.id}} &middot; ${{e.sequence.split('—')[0].trim()}}</span>
            <span class="gate-pill ${{e.releaseGate === 'pre-launch-safe' ? 'ok' : ''}}">${{e.releaseGate}}</span>
          </span>
          <span class="item-title">${{e.subjectA}}</span>
          <span class="item-meta">${{e.trigger}}</span>
        </button>`).join('');
      listEl.querySelectorAll('.item').forEach(btn => btn.onclick = () => {{ current = Number(btn.dataset.i); update(); }});
    }}

    function update() {{
      const e = emails[current];
      document.getElementById('subjA').textContent = `${{e.id}} — A: ${{e.subjectA}}`;
      document.getElementById('subjB').textContent = `B: ${{e.subjectB}}  |  Segment: ${{e.segment}}`;
      document.getElementById('pre').textContent = `Preheader: ${{e.preheader}}`;
      document.getElementById('btnHtml').classList.toggle('active', mode === 'html');
      document.getElementById('btnText').classList.toggle('active', mode === 'text');
      document.getElementById('btnDesktop').classList.toggle('active', width === 'desktop');
      document.getElementById('btnMobile').classList.toggle('active', width === 'mobile');
      frame.classList.toggle('mobile', width === 'mobile');
      if (mode === 'html') {{
        frame.hidden = false; plain.hidden = true;
        frame.srcdoc = e.htmlBody;
      }} else {{
        frame.hidden = true; plain.hidden = false;
        plain.textContent = e.textBody;
      }}
      renderList();
    }}

    document.getElementById('btnHtml').onclick = () => {{ mode = 'html'; update(); }};
    document.getElementById('btnText').onclick = () => {{ mode = 'text'; update(); }};
    document.getElementById('btnDesktop').onclick = () => {{ width = 'desktop'; update(); }};
    document.getElementById('btnMobile').onclick = () => {{ width = 'mobile'; update(); }};
    update();
  </script>
</body>
</html>
"""


def main() -> None:
    HTML_DIR.mkdir(parents=True, exist_ok=True)
    TEXT_DIR.mkdir(parents=True, exist_ok=True)

    manifest: list[dict] = []
    preview_entries: list[dict] = []
    all_merge_tags: set[str] = set()

    for item in EMAILS:
        rendered_html = render_html(item)
        rendered_txt = wrap_plain_text(item["text"], item["kind"])
        validate_email(item, rendered_html, rendered_txt)

        html_rel = f"html/{item['slug']}.html"
        txt_rel = f"text/{item['slug']}.txt"
        (ROOT / html_rel).write_text(rendered_html, encoding="utf-8")
        (ROOT / txt_rel).write_text(rendered_txt, encoding="utf-8")

        tags = sorted(set(re.findall(r"\{\{[a-z0-9_]+\}\}", rendered_html + rendered_txt)))
        all_merge_tags.update(tags)

        entry = {
            "id": item["id"],
            "slug": item["slug"],
            "sequence": item["sequence"],
            "kind": item["kind"],
            "releaseGate": item["releaseGate"],
            "trigger": item["trigger"],
            "segment": item["segment"],
            "subjectA": item["subjectA"],
            "subjectB": item["subjectB"],
            "preheader": item["preheader"],
            "htmlPath": html_rel,
            "textPath": txt_rel,
            "mergeTags": tags,
        }
        manifest.append(entry)
        preview_entries.append({**entry, "htmlBody": rendered_html, "textBody": rendered_txt})

    manifest_doc = {
        "campaign": "Nook Email Marketing & Lifecycle Suite",
        "brand": "nook. — Your secrets, simply kept.",
        "emailCount": len(manifest),
        "allMergeTags": sorted(all_merge_tags),
        "emails": manifest,
    }
    (ROOT / "campaign-manifest.json").write_text(
        json.dumps(manifest_doc, indent=2, ensure_ascii=False) + "\n", encoding="utf-8"
    )
    (ROOT / "preview.html").write_text(build_preview_page(preview_entries), encoding="utf-8")
    print(f"PASS: Rendered and validated {len(manifest)} HTML + {len(manifest)} plain-text emails, manifest, and preview.html")


if __name__ == "__main__":
    main()

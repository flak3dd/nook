# Nook — Email Marketing Campaign Suite

Complete, ready-to-import email marketing and onboarding content for **Nook** (*"Your secrets, simply kept."*), visually and tonally aligned with [`nook-website/`](../../nook-website/index.html) and compliant with the privacy and security copy standards in [`Nook-UI-UX-redesign-specification.md`](../../Nook-UI-UX-redesign-specification.md) and [`nook.md`](/Users/adminuser/Downloads/nook.md).

## What Is Included

- **15 complete emails** across 5 lifecycle tracks (both responsive HTML in [`html/`](html/) and matching 72-column plain text in [`text/`](text/)):
  - **Sequence A — Pre-Launch & Private Pilot (`A0`–`A4`):** Double opt-in confirmation, waitlist welcome, honest security philosophy, behind-the-design & browser demo update, and invite-only Private Pilot release.
  - **Sequence B — Public Launch (`B1`–`B3`):** Public launch announcement, developer workflow spotlight (Directory Secret Scanner, `.env` drift diff, CLI, SSH/JWT), and offline migration from Bitwarden / 1Password / KeePass / browsers.
  - **Sequence C — Post-Download Onboarding (`C1`–`C4`):** Day 0 setup & backup restore test, Day 2 isolated vaults & pastel themes, Day 5 shortcuts/QR 2FA/Security Health/Trash, and Day 10 Windows Portable USB, `--readonly`, Safe Eject & CLI.
  - **Sequence D — Lifecycle & Retention (`D1`–`D2`):** 30-day gentle re-engagement and reusable release/security changelog template.
  - **Transactional (`T1`):** Download receipt & SHA-256 checksum verification guide.
- **Machine-readable manifest:** [`campaign-manifest.json`](campaign-manifest.json) with sequence ordering, trigger delays, release gates, A/B subject lines, preheaders, and target segments.
- **Copy & A/B testing workbook:** [`subject-lines-and-ab-matrix.md`](subject-lines-and-ab-matrix.md) with subject/preheader pairs, CTA variants, and short newsletter/social cross-promo blurbs.
- **Design system & regenerator:** [`templates/email-tokens.json`](templates/email-tokens.json), [`templates/email-base-template.html`](templates/email-base-template.html), and [`build_emails.py`](build_emails.py) (rebuilds all HTML, plain-text, manifest, and [`preview.html`](preview.html), and runs automated copy-compliance checks).
- **Interactive local preview:** Open [`preview.html`](preview.html) in a browser to inspect every email in desktop/mobile widths and light/dark appearance.

## Release Gates (Do Not Skip)

| Track | Gate Status | When Safe to Send |
|---|---|---|
| `A0`–`A3` (Waitlist & Pre-Launch) | `pre-launch-safe` | Ready once your real domain, privacy policy, and double opt-in form are live. |
| `A4` (Private Pilot Invite) | `requires-pilot-gate` | Only after P0 data-loss, auto-lock, passphrase, read-only, and IPC pilot blockers are verified on target OSes. |
| `B1`–`B3`, `C1`–`C4`, `D1`–`D2`, `T1` | `requires-public-release-gate` | Only after signed/notarized installers, verified SHA-256 channels, independent crypto review, and confirmed pricing/commercial terms are live. |

## Regenerating & Linting Content

Edit copy or tokens in `build_emails.py` or `templates/`, then run:

```bash
python3 marketing/email-campaign/build_emails.py
```

The script renders all 15 HTML emails, all 15 plain-text emails, `campaign-manifest.json`, and `preview.html`, and fails loudly if any email contains prohibited security overpromises (such as *"zero footprint"*, *"zero host traces"*, *"military-grade"*, *"unhackable"*, or *"automatic multi-device sync"*), invented domains, or missing compliance footers.

## Merge Tag Reference

Replace or map these placeholders in your ESP (Resend, Postmark, Buttondown, Loops, ConvertKit, MailerLite, or Cloudflare Email Service):

| Placeholder | Example / Notes |
|---|---|
| `{{first_name}}` | Subscriber first name (set ESP fallback to `there`) |
| `{{os_platform}}` | `macOS`, `Windows`, or `macOS & Windows` |
| `{{site_url}}` | Your real HTTPS website URL once deployed |
| `{{demo_url}}` | `{{site_url}}#demo` (fictional browser demo) |
| `{{download_url}}` | Authenticated HTTPS download page |
| `{{checksum_url}}` | Authenticated SHA-256 checksums / verification page |
| `{{docs_url}}` | Migration, backup & CLI documentation URL |
| `{{pilot_guide_url}}` | Private Pilot quick-start & feedback instructions |
| `{{security_policy_url}}` | Published security & privacy policy URL |
| `{{release_notes_url}}` | Release notes page for changelog sends |
| `{{confirm_url}}` | Double opt-in verification link (`A0`) |
| `{{pricing_summary}}` | Confirmed pricing line (leave empty or TBC until finalised) |
| `{{sender_name}}` | Founder / team sign-off name |
| `{{feedback_email}}` | Support / reply inbox |
| `{{unsubscribe_url}}` | One-click unsubscribe link (required on all marketing sends) |
| `{{postal_address}}` | Required sender mailing address (CAN-SPAM / Spam Act) |

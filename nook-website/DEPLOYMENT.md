# Nook website: deployment and launch

This is a static, pre-launch site. The source is a working copy; the original site is not modified. The site does not include a live checkout, payment processing, license issuance, email collection, or public download links.

## Build and preview locally

Requires Node.js. From this directory run:

```sh
node scripts/build.mjs
python3 -m http.server 5174 --bind 127.0.0.1 --directory dist
```

The build script recreates `dist/` from a strict allowlist of public files. It does not copy this guide, `TODO.md`, local settings, app source, or secrets. Never put credentials into HTML, JavaScript, `dist/`, or version control. The local preview and Cloudflare both serve `dist/`; rebuild after edits to update the preview.

## Cloudflare Workers static assets

1. Review the app's production-readiness blockers and approve the public copy and actual release before launch. Choose a Cloudflare account, Worker name and domain. Change the `name` in `wrangler.jsonc` to a name available in that account.
2. Install or run the current Cloudflare Wrangler CLI and authenticate with the intended account. For example, `npx wrangler@4 login`; follow Cloudflare’s sign-in and account-selection prompts. Do not paste tokens or secrets into project files.
3. Run `node scripts/build.mjs`, inspect `dist/`, and then deploy from this directory with `npx wrangler@4 deploy`. `wrangler.jsonc` serves only `./dist` as static assets. Configure the chosen custom domain in Cloudflare after the initial deployment.
4. Set `NOOK_SITE_ORIGIN` to the final HTTPS origin (no trailing slash), for example `https://nook.example`, and rebuild before deploying. The build rewrites the canonical URL, `og:url` and `og:image` from that value. Without it, those URLs stay root-relative and are not valid social or SEO absolutes. Do not invent a domain in source control. `_headers` already sends CSP, HSTS and `nosniff`; confirm the chosen Cloudflare product applies that file (Workers static assets and Pages both honor `_headers`). Add a sitemap with the real domain if needed.
5. Verify the deployed homepage, CSS, JavaScript, image, route manifest, mobile layout, demo and FAQ. Rebuild before every deployment. Consult Cloudflare’s current documentation: <https://developers.cloudflare.com/workers/static-assets/>.

An alternative is Cloudflare Pages Direct Upload of `dist/`: <https://developers.cloudflare.com/pages/get-started/direct-upload/>. Pick one Cloudflare product deliberately; Pages and Workers have separate deployment and configuration paths.

## Purchase and Stripe test path — not active

Before enabling sales, confirm the currency, price, tax and billing model, refund/support terms, payment provider, availability and license/delivery policy. Confirm that the desktop application has passed its production-release gates, including trusted installers and security/data-recovery work. The existing review identifies material blockers; this site does not resolve them.

If Stripe is chosen, use Stripe **test mode** first. A hosted Payment Link may be appropriate for a simple purchase, but deciding how orders produce licenses or downloads remains necessary. Alternatively, implement a Cloudflare-native backend that creates Checkout Sessions using server-side secrets and verifies signed Stripe webhook events, persists payment/fulfillment state durably and idempotently, and grants access only after a verified successful payment. Never put a Stripe secret key in frontend code and never treat a redirect or client-supplied success flag as proof of payment. Test failed/cancelled payments, duplicate and delayed webhooks, refunds and fulfillment before enabling live mode. A payment link alone is not a finished fulfillment system.

The disabled purchase button and pre-launch messaging must remain until the provider, commercial details, payment/fulfillment integration and release readiness are approved. No Cloudflare deployment, Stripe account connection or checkout has been completed by this setup.

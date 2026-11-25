import Foundation
import Testing
@testable import NookCore

@Suite("SmartVaultParser & Folders")
struct SmartVaultParserTests {
    private let sampleSocialOpsEnv = """
    # social-ops credentials — chmod 600, never commit.
    # Every key is optional: `social-ops health` shows what each platform needs.

    # --- open tier -------------------------------------------------------------
    MASTODON_BASE_URL=https://mastodon.social
    MASTODON_TOKEN=tok_mastodon_demo
    MASTODON_CLIENT_KEY=ck_mastodon_demo
    MASTODON_CLIENT_SECRET=cs_mastodon_demo
    # MASTODON_VISIBILITY=public

    BSKY_HANDLE=xbrainapp.bsky.social
    BSKY_APP_PASSWORD=pass_bsky_demo
    # BSKY_PDS=https://bsky.social

    REDDIT_CLIENT_ID=
    REDDIT_CLIENT_SECRET=
    REDDIT_USERNAME=user@example.com
    REDDIT_PASSWORD=pass_reddit_demo
    # REDDIT_SUBREDDIT=
    # REDDIT_USER_AGENT=socialops/1.0 by /u/you

    # --- product apps ----------------------------------------------------------
    X_API_KEY=
    X_API_SECRET=
    X_ACCESS_TOKEN=
    X_ACCESS_SECRET=

    THREADS_USER_ID=spaceapp.cloud
    THREADS_ACCESS_TOKEN=tok_threads_demo
    # Threads app (2026-11-15): app token verified live via graph.threads.net
    # client_credentials; user token still pending (authorize → code → exchange).
    THREADS_APP_ID=2143570049588539
    THREADS_APP_SECRET=sec_threads_demo
    # Meta app-owner login (no API use): owner@example.com

    LINKEDIN_ACCESS_TOKEN=
    # urn:li:person:<id> — find it with GET https://api.linkedin.com/v2/me
    LINKEDIN_AUTHOR_URN=

    FB_PAGE_ID=
    FB_PAGE_TOKEN=

    IG_USER_ID=
    META_ACCESS_TOKEN=

    # --- chat channels ---------------------------------------------------------
    TELEGRAM_BOT_TOKEN=
    TELEGRAM_CHAT_ID=

    DISCORD_BOT_TOKEN=
    DISCORD_CHANNEL_ID=

    # --- behaviour -------------------------------------------------------------
    # SOCIALOPS_DRY_RUN=1
    # SOCIALOPS_RATE=5
    # SOCIALOPS_TIMEOUT=20
    # SOCIALOPS_TARGET=
    # SOCIALOPS_PLATFORMS=mastodon,bluesky
    """

    @Test("Parses social-ops .env into wealthclaw folder with grouped services, comments, and masking")
    func parsesDotEnvIntoFolder() {
        #expect(SmartVaultParser.looksLikeAutoSortable(sampleSocialOpsEnv))

        let preview = SmartVaultParser.parse(sampleSocialOpsEnv, folderName: "wealthclaw")
        #expect(preview.folderName == "wealthclaw")
        #expect(preview.populatedNoteCount == 4)
        #expect(preview.emptyTemplateNoteCount == 6)
        #expect(preview.notes.allSatisfy { $0.folder == "wealthclaw" })

        let titles = preview.notes.map(\.title)
        #expect(titles.prefix(5) == ["Mastodon", "Bluesky", "Reddit", "Threads", "Overview & Behaviour"])
        #expect(titles.contains("X (Twitter)"))
        #expect(titles.contains("LinkedIn"))
        #expect(titles.contains("Facebook"))
        #expect(titles.contains("Instagram & Meta"))
        #expect(titles.contains("Telegram"))
        #expect(titles.contains("Discord"))

        let mastodon = preview.notes.first { $0.title == "Mastodon" }!
        #expect(mastodon.secrets.count == 4)
        #expect(mastodon.secrets[0].label == "MASTODON_BASE_URL")
        #expect(mastodon.secrets[0].isMaskedByDefault == false)
        #expect(mastodon.secrets[1].label == "MASTODON_TOKEN")
        #expect(mastodon.secrets[1].isMaskedByDefault == true)
        #expect(mastodon.body.contains("MASTODON_VISIBILITY=public"))

        let bluesky = preview.notes.first { $0.title == "Bluesky" }!
        #expect(bluesky.category == .login)
        #expect(bluesky.secrets.first { $0.label == "BSKY_HANDLE" }?.isMaskedByDefault == false)
        #expect(bluesky.secrets.first { $0.label == "BSKY_APP_PASSWORD" }?.isMaskedByDefault == true)

        let threads = preview.notes.first { $0.title == "Threads" }!
        #expect(threads.secrets.count == 4)
        #expect(threads.body.contains("Threads app (2026-11-15)"))
        #expect(threads.body.contains("Meta app-owner login"))
        #expect(threads.secrets.first { $0.label == "THREADS_APP_ID" }?.isMaskedByDefault == false)
        #expect(threads.secrets.first { $0.label == "THREADS_ACCESS_TOKEN" }?.isMaskedByDefault == true)

        let linkedin = preview.notes.first { $0.title == "LinkedIn" }!
        #expect(linkedin.body.contains("urn:li:person:<id>"))

        let overview = preview.notes.first { $0.title == "Overview & Behaviour" }!
        #expect(overview.body.contains("social-ops credentials"))
        #expect(overview.body.contains("SOCIALOPS_DRY_RUN=1"))
    }

    @Test("Can filter out empty template groups and export note secrets as .env")
    func skipEmptyGroupsAndExportEnv() {
        let preview = SmartVaultParser.parse(
            sampleSocialOpsEnv,
            folderName: "wealthclaw",
            includeEmptyGroups: false
        )
        #expect(preview.notes.count == 5)
        #expect(!preview.notes.contains { $0.title == "Telegram" })

        let bluesky = preview.notes.first { $0.title == "Bluesky" }!
        let exported = bluesky.asDotEnvLines(includeEmpty: false)
        #expect(exported == "BSKY_HANDLE=xbrainapp.bsky.social\nBSKY_APP_PASSWORD=pass_bsky_demo")
    }

    @Test("Plain prose notes are not misclassified as auto-sortable credentials")
    func plainProseNotMisclassified() {
        let prose = """
        Remember to pick up groceries tonight.
        Meeting with design team at 3pm to discuss pastel colors.
        See https://example.com?foo=bar for reference.
        """
        #expect(!SmartVaultParser.looksLikeAutoSortable(prose))
    }

    @Test("Legacy NoteItem JSON without folder or mode decodes cleanly")
    func legacyNoteDecoding() throws {
        let legacyJSON = """
        {
          "id": "94DCC844-C147-4830-BEBD-67DE944B93F6",
          "title": "Legacy Note",
          "category": "note",
          "body": "Plain text",
          "secrets": [],
          "isPinned": false,
          "createdAt": 0,
          "updatedAt": 0
        }
        """
        let decoded = try JSONDecoder().decode(NoteItem.self, from: Data(legacyJSON.utf8))
        #expect(decoded.folder == nil)
        #expect(decoded.mode == .basic)
        #expect(decoded.matches(query: "Legacy"))
    }
}

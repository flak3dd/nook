# NOOK vault format

Nook keeps one vault format and two readers: Swift on macOS and C# on Windows. They are not generated from a shared native library.

A single C or Rust core with bindings would remove drift, but it would also replace both Argon2id implementations and the AES-GCM envelope at the same time. Existing v1, v2 and v3 vaults have to keep opening. That rewrite is a larger compatibility risk than the drift it is meant to stop. The format is small and already specified by the code that ships.

This directory is the contract instead:

- `NOOKv3.md` (this file) is the normative description.
- `golden-vectors.json` holds passphrase, salt, KDF parameters, derived key and complete vault bytes.
- `Sources/NookCore/Resources/eff-large-wordlist.txt` is the shared EFF large wordlist (7,776 words).
- `Tests/NookCoreTests/GoldenVaultVectorsTests.swift` and `windows/Nook.Core.Tests/GoldenVaultVectorsTests.cs` both load `golden-vectors.json`. Each implementation must re-derive the key and decrypt the vault. The keys were also checked with an independent Python Argon2id and PBKDF2 implementation before they were committed.

Limits below are enforced by both readers before any KDF work starts. A vault inside these limits remains readable. A vault outside them is rejected and is not treated as ciphertext corruption, so it does not trigger backup replacement.

## Envelope

| Version | Magic | Key |
| --- | --- | --- |
| 1 | `NOOKv1` | 32-byte device key. Payload is AES-256-GCM `nonce \| ciphertext \| tag`. AAD is the 6-byte magic. |
| 2 | `NOOKv2` | PBKDF2-HMAC-SHA256, or a device key when `protection` is `keychain`. |
| 3 | `NOOKv3` | Argon2id, or PBKDF2 when a keyfile is bound to a v2-style header that had to become v3. |

v2 and v3 layout, big-endian:

```
magic (6) || header_length (uint32) || header_json || nonce (12) || ciphertext || tag (16)
```

`header_length` is 1 to 16384. The header JSON is the AAD together with the magic and the length field. AES-256-GCM uses a 12-byte nonce and a 16-byte tag. Payload JSON may be raw DEFLATE when `compression` is `deflate`. Decompression stops at 128 MiB.

Header fields use these JSON names: `version`, `protection` (`keychain` or `passphrase`), `kdf` (`pbkdf2` or `argon2id`), `salt` (base64), `iterations`, `memoryKiB`, `timeCost`, `parallelism`, `requiresKeyfile`, `compression`. Unknown `kdf` values are rejected. They are not treated as PBKDF2.

An absent `kdf` means Argon2id when `version` is 3 or newer, and PBKDF2 otherwise.

## Key derivation

PBKDF2 is HMAC-SHA256. Iterations must be from 1 to 10,000,000. The default for new vaults is 600,000.

Argon2id is RFC 9106, version 0x13, no secret and no associated data, 32-byte tag. Parameters must satisfy all of:

- memory 8 KiB to 262,144 KiB (256 MiB)
- time cost 1 to 10
- parallelism 1 to 16
- `max(memoryKiB, 8 * parallelism) * timeCost` at most 1,048,576

The default for new vaults is 16 MiB, time cost 3, parallelism 1.

An optional keyfile is mixed before the KDF:

```
HMAC-SHA256(key = SHA256(keyfile bytes), message = UTF-8 passphrase)
```

If the keyfile is absent, the KDF input is the UTF-8 passphrase itself. A keyfile is not a second factor. The header flag `requiresKeyfile` only means the file is required to derive the same key.

## Document JSON

The decrypted payload is a JSON object. `notes` is required. `schemaVersion`, `quickLaunchItems` and `purgedNoteIds` may be absent. Dates are seconds since 2001-01-01T00:00:00Z, which is Swift's `Date` encoding. `purgedNoteIds` lists notes that were permanently deleted. A merge must not add those notes back.

Device-key vaults store the 32-byte key in the macOS Keychain (`WhenUnlockedThisDeviceOnly`) or in a DPAPI blob on Windows. If that key is missing, the app does not create a replacement and does not overwrite the vault.

using System.ComponentModel.DataAnnotations;
using System.ComponentModel.DataAnnotations.Schema;
using DirectoryManager.Data.Enums;
using DirectoryManager.Data.Models.BaseModels;

namespace DirectoryManager.Data.Models.Reviews
{
    public class DirectoryEntryReview : UserStateInfo
    {
        [Key]
        public int DirectoryEntryReviewId { get; set; }

        // FK → DirectoryEntry
        [Required]
        public int DirectoryEntryId { get; set; }

        public DirectoryEntry DirectoryEntry { get; set; } = null!;

        // PGP identity
        // Full primary key fingerprint (40 hex chars). Store canonical UPPERCASE/NO-SPACES.
        [Required]
        [MaxLength(40)]
        public string AuthorFingerprint { get; set; } = string.Empty;

        // Optional: armored public key you verified against (helps future re-verification)
        public string? AuthorPublicKeyArmor { get; set; }

        // Member identity (username + password account) — the second way to review.
        // Null for PGP reviews. For member reviews AuthorFingerprint holds a synthetic key that
        // contains no hex digits (see MemberAuthor in the web project), so it can never match a
        // PGP fingerprint, the listing's key or the directory's moderator key.
        [MaxLength(36)]
        public string? AuthorUserId { get; set; }

        // Snapshot of the member's username when the review was written (usernames can't be
        // changed). Cleared when the member deletes their account.
        [MaxLength(32)]
        public string? AuthorUsername { get; set; }

        // Optional, user-friendly alias/handle derived from fingerprint (or signed claim)
        [MaxLength(64)]
        public string? AuthorHandle { get; set; } // e.g., bech32/“petname”

        // Optional, user-picked display name with a signed binding to fingerprint
        [MaxLength(64)]
        public string? DisplayName { get; set; }

        public string? DisplayNameSignatureArmor { get; set; } // clearsigned assertion blob

        // Review content
        [Range(1, 5)]
        public byte? Rating { get; set; }

        [MaxLength(200)]
        public string? Title { get; set; }

        [Required]
        public string Body { get; set; } = string.Empty;

        public string RejectionReason { get; set; } = string.Empty;

        // Moderation & lifecycle
        public ReviewModerationStatus ModerationStatus { get; set; } = ReviewModerationStatus.Pending;

        // Minimal audit without storing sensitive data
        // Store SHA-256 hex (or base32) of the submission/deletion signatures for audit linking
        [MaxLength(64)]
        public string? PostSignatureHash { get; set; }

        [MaxLength(64)]
        public string? DeletionSignatureHash { get; set; }

        // Rate-limiting without raw IP: HMAC(IP) with server-secret pepper → hex
        [MaxLength(64)]
        public string? SourceIpHash { get; set; }

        [MaxLength(128)]
        public string? OrderId { get; set; }

        [MaxLength(2048)]
        public string? OrderUrl { get; set; }

        // Optional free-text supplied alongside the order-proof URL (e.g. a receiving
        // wallet address, an order reference, etc.). For crowd (non-official) reviews
        // this is internal/moderation use only and never shown publicly. For official
        // reviews it is surfaced publicly under an expandable "Verification details"
        // disclosure on the listing page, since official reviews are authored by
        // Monerica itself.
        [MaxLength(2048)]
        public string? OrderProofContext { get; set; }

        // Optional swap facts the reviewer may state on an exchange listing (see ReviewSwapFacts):
        // how long the swap took, in minutes, and how many confirmations the exchange waited for.
        // Self-reported and unchecked; shown as one quiet line under the review.
        [Range(1, 43200)]
        public int? ProcessingMinutes { get; set; }

        [Range(0, 1000)]
        public int? Confirmations { get; set; }

        // =========================================================
        // Automated moderation audit
        //
        // Written by the DirectoryManager.ReviewModerator background job when it
        // evaluates an order-URL-bearing review. AutoModerationResult stays at None
        // for anything a human handled, so an automatic action is always
        // distinguishable from a manual one. AutoModerationReason captures the
        // machine-readable "why" (approved/rejected/flagged/retry). The attempt
        // counters drive back-off for orders that are still in progress.
        // =========================================================
        public AutoModerationResult AutoModerationResult { get; set; } = AutoModerationResult.None;

        [MaxLength(512)]
        public string? AutoModerationReason { get; set; }

        public DateTime? AutoModeratedAtUtc { get; set; }

        public int AutoModerationAttemptCount { get; set; }

        public DateTime? LastAutoModerationAttemptUtc { get; set; }

        // USD value the worker computed for the swap (deposit leg) at verification time.
        // Null until a price source is available; used to explain the money-band tag.
        [Column(TypeName = "decimal(18,2)")]
        public decimal? VerifiedOrderUsdValue { get; set; }

        // =========================================================
        // AI order check
        //
        // Written by the DirectoryManager.ReviewOrderChecker job. It opens the order link the
        // reviewer gave, reads the page and records whether it looks like a real, finished order
        // on this listing's own site. The job itself never approves, rejects or edits a review.
        // Since 2026-11-26 (owner's request) it also sets AiOrderAutoApprove when every strict
        // rule passed, and the site then approves that review by itself (ReviewAutoApprover).
        // =========================================================
        public AiOrderCheckResult AiOrderCheckResult { get; set; } = AiOrderCheckResult.NotChecked;

        // Plain-language explanation for the moderator (what the page showed and why).
        [MaxLength(1500)]
        public string? AiOrderCheckSummary { get; set; }

        // Order state the page showed (Completed, Sending, Refunded, ...).
        public OrderProofStatus? AiOrderStatus { get; set; }

        // Approximate USD value of what the customer sent, when it could be worked out.
        [Column(TypeName = "decimal(18,2)")]
        public decimal? AiOrderUsdValue { get; set; }

        // Tag names the check suggests (comma-separated). Suggestion only; never applied by the job.
        [MaxLength(400)]
        public string? AiSuggestedTags { get; set; }

        // Step-by-step record of the check: pages opened, value typed in, facts found.
        public string? AiOrderCheckDetails { get; set; }

        public DateTime? AiOrderCheckedUtc { get; set; }

        public int AiOrderCheckAttempts { get; set; }

        [MaxLength(100)]
        public string? AiOrderCheckModel { get; set; }

        // Set by the admin "Check again" button; the job checks the review on its next run
        // whatever its moderation status, then clears this.
        public bool AiOrderCheckQueued { get; set; }

        // True when the last check passed every strict rule for publishing without a person
        // (see OrderAutoApproveRules). Read once by the site's ReviewAutoApprover, then cleared.
        public bool AiOrderAutoApprove { get; set; }

        // When the site approved this review by itself after the order check. Null = a person did.
        public DateTime? AutoApprovedUtc { get; set; }

        // =========================================================
        // Official review
        //
        // When IsOfficial = true, this review is marked as an official
        // Monerica review: it is pinned above the user reviews and
        // badged accordingly. All substantive detail lives in the
        // review Body; the only extra structured fields are an optional
        // image link and the date it was tested/verified.
        // =========================================================
        public bool IsOfficial { get; set; }

        // =========================================================
        // Retracted / struck-through review
        //
        // When true, the review is kept and still shown, but its entire body is
        // rendered with a strike-through. Used when an author later retracts a
        // review (e.g. an issue was fixed) and we want to visibly cross it out
        // rather than delete it. Admin-toggled on the review edit page.
        // =========================================================
        public bool IsStruckThrough { get; set; }

        // Date the listing was tested/verified, stored as a UTC date (date-only).
        public DateTime? TestedAt { get; set; }

        // Optional link to an image (e.g. a screenshot) shown with the review.
        [MaxLength(2048)]
        public string? ImageUrl { get; set; }

        // Optional blockchain explorer links for the swap's send/receive legs.
        // Shown only on official reviews.
        [MaxLength(2048)]
        public string? SendingTxUrl { get; set; }

        [MaxLength(2048)]
        public string? ReceivingTxUrl { get; set; }

        // Optional link to a screenshot of an AML / coin-score check result
        // (e.g. an AMLBot transaction risk report) for the funds involved in
        // the swap. Shown only on official reviews.
        [MaxLength(2048)]
        public string? AmlScreenshotUrl { get; set; }

        // Concurrency

        // True when this review's AuthorFingerprint matches the listing's verified
        // PGP key (entry.PgpKey). Set by the presentation layer so the UI can
        // visibly mark reviews authored by the actual site/listing owner.
        [NotMapped]
        public bool IsOwner { get; set; }

        public ICollection<DirectoryEntryReviewComment> Comments { get; set; } = new List<DirectoryEntryReviewComment>();

        public ICollection<DirectoryEntryReviewTag> ReviewTags { get; set; } = new List<DirectoryEntryReviewTag>();
    }
}
using DirectoryManager.Web.Extensions;
using System.Security.Cryptography;
using System.Text;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.DataProtection;
using DirectoryManager.Data.Enums;
using DirectoryManager.Data.Helpers;
using DirectoryManager.Data.Models;
using DirectoryManager.Data.Models.Reviews;
using DirectoryManager.Data.Repositories.Interfaces;
using DirectoryManager.Utilities.Validation;
using DirectoryManager.Web.Constants;
using DirectoryManager.Web.Helpers;
using DirectoryManager.Web.Models;
using DirectoryManager.Web.Models.Reviews;
using DirectoryManager.Web.Services.Interfaces;
using Microsoft.AspNetCore.Mvc;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;

namespace DirectoryManager.Web.Controllers
{
    [Route("directory-entry-reviews")]
    public class DirectoryEntryReviewsController : BaseController
    {
        /// <summary>Most reviews of one listing that may wait for a moderator at once, counted over 24 hours.</summary>
        public const int MaxWaitingReviewsPerListingPerDay = 3;

        private const string SesssionExpiredMessage = "Session expired, your review message was not saved, please start over!";
        private const string FlowKind = "review";
        private static readonly char[] CodeAlphabet = StringConstants.CodeAlphabet.ToCharArray();

        // Prevents double-POST without cookies or JS.
        private static readonly FlowSubmitGuard SubmittedFlows = new();

        private readonly IMemoryCache cache;
        private readonly ICaptchaService captcha;
        private readonly IPgpService pgp;
        private readonly IDirectoryEntryReviewRepository directoryEntryReviewRepository;
        private readonly IDirectoryEntryRepository directoryEntryRepository;
        private readonly IUserContentModerationService moderation;
        private readonly IRaffleRepository raffleRepository;
        private readonly ISubcategoryRepository subcategoryRepository;
        private readonly IReviewTagRepository reviewTagRepository;
        private readonly IDirectoryEntryReviewTagRepository reviewTagLinkRepository;
        private readonly IDataProtectionProvider dataProtection;

        public DirectoryEntryReviewsController(
            IDirectoryEntryReviewRepository repo,
            IMemoryCache cache,
            ICaptchaService captcha,
            IPgpService pgp,
            IDirectoryEntryRepository directoryEntryRepository,
            IUserContentModerationService moderation,
            IRaffleRepository raffleRepository,
            ISubcategoryRepository subcategoryRepository,
            IReviewTagRepository reviewTagRepository,
            IDirectoryEntryReviewTagRepository reviewTagLinkRepository,
            IDataProtectionProvider dataProtection)
            : base(cache)
        {
            this.directoryEntryReviewRepository = repo;
            this.cache = cache;
            this.captcha = captcha;
            this.pgp = pgp;
            this.directoryEntryRepository = directoryEntryRepository;
            this.moderation = moderation;
            this.raffleRepository = raffleRepository;
            this.subcategoryRepository = subcategoryRepository;
            this.reviewTagRepository = reviewTagRepository;
            this.reviewTagLinkRepository = reviewTagLinkRepository;
            this.dataProtection = dataProtection;
        }

        [HttpGet("begin")]
        public IActionResult BeginGet() => this.NotFound();

        [HttpPost("begin")]
        [IgnoreAntiforgeryToken]
        public async Task<IActionResult> Begin([FromForm] int directoryEntryId, [FromForm] string? website)
        {
            if (!string.IsNullOrWhiteSpace(website))
            {
                return this.BadRequest();
            }

            var entry = await this.directoryEntryRepository.GetByIdAsync(directoryEntryId);
            if (entry is null || entry.ReviewsDisabled || entry.DirectoryStatus == DirectoryStatus.Removed)
            {
                return this.NotFound();
            }

            // No server state yet: the flow is only stored once the captcha is solved.
            var flowId = Guid.NewGuid();
            var ticket = PreCaptchaFlowTicket.Issue(this.dataProtection, FlowKind, flowId, directoryEntryId);
            return this.RedirectToAction(nameof(this.Captcha), new { flowId, ticket });
        }

        [HttpGet("captcha")]
        public IActionResult Captcha(Guid flowId, string? ticket)
        {
            if (!this.TryGetFlowOrTicket(flowId, ticket, out var directoryEntryId))
            {
                return this.BadRequest(SesssionExpiredMessage);
            }

            this.ViewBag.FlowId = flowId;
            this.ViewBag.FlowTicket = ticket;
            this.ViewBag.DirectoryEntryId = directoryEntryId;
            this.ViewBag.CaptchaPurpose = "review";

            return this.View();
        }

        [HttpPost("captcha")]
        [ValidateAntiForgeryToken]
        public IActionResult CaptchaPost(Guid flowId, string? ticket)
        {
            if (!this.TryGetFlowOrTicket(flowId, ticket, out var directoryEntryId))
            {
                return this.BadRequest(SesssionExpiredMessage);
            }

            if (!this.captcha.IsValid(this.Request))
            {
                this.ModelState.AddModelError(string.Empty, "Captcha failed. Please try again.");
                this.ViewBag.FlowId = flowId;
                this.ViewBag.FlowTicket = ticket;
                this.ViewBag.DirectoryEntryId = directoryEntryId;
                this.ViewBag.CaptchaPurpose = "review";
                return this.View("Captcha");
            }

            // First server-side state for this flow is created only now, after the captcha.
            if (!this.TryGetFlow(flowId, out var state))
            {
                state = CreateFlow(directoryEntryId);
            }

            state.CaptchaOk = true;
            this.cache.Set(CacheKey(flowId), state, state.ExpiresUtc);
            return this.RedirectToAction(nameof(this.SubmitKey), new { flowId });
        }

        [HttpGet("submit-key")]
        public IActionResult SubmitKey(Guid flowId)
        {
            if (!this.TryGetFlow(flowId, out var state))
            {
                return this.BadRequest(SesssionExpiredMessage);
            }

            if (!state.CaptchaOk)
            {
                return this.RedirectToAction(nameof(this.Captcha), new { flowId });
            }

            this.ViewBag.FlowId = flowId;
            this.ViewBag.DirectoryEntryId = state.DirectoryEntryId;
            return this.View();
        }

        [HttpPost("submit-key")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> SubmitKeyPost(Guid flowId, string pgpArmored)
        {
            if (!this.TryGetFlow(flowId, out var state))
            {
                return this.BadRequest(SesssionExpiredMessage);
            }

            if (!state.CaptchaOk)
            {
                return this.RedirectToAction(nameof(this.Captcha), new { flowId });
            }

            var fp = (pgpArmored?.Length ?? 0) > IntegerConstants.MaxPgpArmoredChars
                ? null
                : this.pgp.GetFingerprint(pgpArmored);
            if (string.IsNullOrWhiteSpace(fp))
            {
                this.ModelState.AddModelError(string.Empty, "Invalid PGP public key.");
                this.ViewBag.FlowId = flowId;
                this.ViewBag.DirectoryEntryId = state.DirectoryEntryId;
                return this.View("SubmitKey");
            }

            // Refused as soon as the key is known (checked again on submit).
            if (await this.PgpAuthorBlockedAsync(fp, this.HttpContext.RequestAborted))
            {
                this.ModelState.AddModelError(string.Empty, ReviewerBlocks.KeyBlockedMessage);
                this.ViewBag.FlowId = flowId;
                this.ViewBag.DirectoryEntryId = state.DirectoryEntryId;
                return this.View("SubmitKey");
            }

            var expectedNormalized = GenerateChallengeCodeNormalized(IntegerConstants.ChallengeLength);
            var plaintextForUser = FormatChallengeCodeForHumans(expectedNormalized);
            string cipher;
            try
            {
                cipher = this.pgp.EncryptTo(pgpArmored, plaintextForUser);
            }
            catch (Exception)
            {
                // Sign-only keys (or keys whose encryption subkey expired/was revoked) can't receive
                // the one-time code — show a clear error instead of a 500.
                this.ModelState.AddModelError(
                    string.Empty,
                    "This PGP key can't be used: it has no usable encryption key (it is sign-only, or its encryption " +
                    "subkey has expired or been revoked). We verify you by encrypting a one-time code to your key, so " +
                    "please use a key with a current encryption subkey.");
                this.ViewBag.FlowId = flowId;
                this.ViewBag.DirectoryEntryId = state.DirectoryEntryId;
                return this.View("SubmitKey");
            }

            lock (state.Sync)
            {
                // Once verified, the identity is fixed for this flow: a different key needs a new flow.
                if (state.ChallengeSolved)
                {
                    return this.BadRequest("This session is already verified with a key. Start over to use a different key.");
                }

                state.PgpArmored = pgpArmored;
                state.PgpFingerprint = fp;
                state.ChallengeCode = expectedNormalized;
                state.ChallengeCiphertext = cipher;
                state.VerifyAttempts = 0;

                // A newly submitted key must prove itself: never carry over a challenge solved
                // with a different key earlier in this flow.
                state.ChallengeSolved = false;
            }

            this.cache.Set(CacheKey(flowId), state, state.ExpiresUtc);
            return this.RedirectToAction(nameof(this.VerifyCode), new { flowId });
        }

        [HttpGet("verify-code")]
        public IActionResult VerifyCode(Guid flowId)
        {
            if (!this.TryGetFlow(flowId, out var state))
            {
                return this.BadRequest(SesssionExpiredMessage);
            }

            if (string.IsNullOrWhiteSpace(state.ChallengeCiphertext))
            {
                return this.RedirectToAction(nameof(this.SubmitKey), new { flowId });
            }

            this.ViewBag.FlowId = flowId;
            this.ViewBag.Ciphertext = state.ChallengeCiphertext;
            this.ViewBag.DirectoryEntryId = state.DirectoryEntryId;

            return this.View();
        }

        [HttpPost("verify-code")]
        [ValidateAntiForgeryToken]
        public IActionResult VerifyCodePost(Guid flowId, string code)
        {
            if (!this.TryGetFlow(flowId, out var state))
            {
                return this.BadRequest(SesssionExpiredMessage);
            }

            if (string.IsNullOrWhiteSpace(state.ChallengeCode))
            {
                return this.RedirectToAction(nameof(this.SubmitKey), new { flowId });
            }

            var submitted = NormalizeSubmittedCode(code);

            state.VerifyAttempts++;
            if (state.VerifyAttempts > IntegerConstants.MaxVerifyAttempts)
            {
                this.cache.Remove(CacheKey(flowId));
                return this.BadRequest("Too many attempts. Please start over.");
            }

            bool codeOk;
            lock (state.Sync)
            {
                // Check the code and mark solved in one step relative to submit-key, so the
                // verified fingerprint is always the one this code was issued for.
                codeOk = CodesMatchConstantTime(submitted, state.ChallengeCode);
                if (codeOk)
                {
                    state.ChallengeSolved = true;
                }
            }

            if (!codeOk)
            {
                this.ModelState.AddModelError(
                    string.Empty,
                    "That code doesn't match. Decrypt the message again and enter the code exactly as shown (dashes/spaces don't matter).");

                this.ViewBag.FlowId = flowId;
                this.ViewBag.Ciphertext = state.ChallengeCiphertext;
                this.ViewBag.DirectoryEntryId = state.DirectoryEntryId;

                this.cache.Set(CacheKey(flowId), state, state.ExpiresUtc);
                return this.View("VerifyCode");
            }

            this.cache.Set(CacheKey(flowId), state, state.ExpiresUtc);
            return this.RedirectToAction(nameof(this.Compose), new { flowId });
        }

        [HttpGet("compose")]
        public async Task<IActionResult> Compose(Guid flowId)
        {
            if (!this.TryGetFlow(flowId, out var state))
            {
                return this.BadRequest(SesssionExpiredMessage);
            }

            if (!state.ChallengeSolved)
            {
                return this.RedirectToAction(nameof(this.VerifyCode), new { flowId });
            }

            if (await this.PgpAuthorBlockedAsync(state.PgpFingerprint, this.HttpContext.RequestAborted))
            {
                this.cache.Remove(CacheKey(flowId));
                return this.PostingUnavailable();
            }

            var vm = new CreateDirectoryEntryReviewInputModel
            {
                DirectoryEntryId = state.DirectoryEntryId
            };

            var entry = await this.directoryEntryRepository.GetByIdAsync(state.DirectoryEntryId);
            this.ViewBag.DirectoryEntryName = entry?.Name ?? "Listing";
            this.ViewBag.FlowId = flowId;
            this.ViewBag.PgpFingerprint = state.PgpFingerprint;
            this.ViewBag.RequireVerification =
                entry is not null && await this.SubcategoryRequiresVerificationAsync(entry.SubCategoryId);
            this.ViewBag.RequireVerificationDetails = entry?.RequireReviewVerificationDetails == true;
            this.ViewBag.ShowSwapFacts = ReviewSwapFacts.AppliesToCategory(entry?.SubCategory?.Category?.CategoryKey);

            if (entry is not null && await this.KeyHasMemberReviewAsync(state.PgpFingerprint, entry.DirectoryEntryId, CancellationToken.None))
            {
                // Said up front, before the reviewer writes anything (enforced again on submit).
                this.ModelState.AddModelError(string.Empty, ReviewerKeyRules.KeyAlreadyReviewedViaMemberMessage);
            }

            // Tags the reviewer can suggest: enabled AND flagged public (ReviewerSelectable).
            // Admin-only tags (e.g. "Valid Order", "Suspicious Review") are excluded from the
            // public picker but still usable by moderators. The admin sees the reviewer's
            // selection and can approve or modify it during moderation.
            this.ViewBag.AvailableReviewTags = (await this.reviewTagRepository.ListEnabledAsync())
                .Where(t => t.ReviewerSelectable)
                .ToList();

            return this.View(vm);
        }

        [HttpPost("compose")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> ComposePost(Guid flowId, CreateDirectoryEntryReviewInputModel input, CancellationToken ct)
        {
            // Blocks a double-submit of the same flow. The claim is released on EVERY path that
            // doesn't save the review (validation errors, too-short text, etc.) so the reviewer can
            // fix the form and resubmit; only a saved review keeps it. A duplicate POST that lands
            // while the first is still running waits for it: Thanks only if the first actually
            // saved; otherwise it is processed normally (or sent back to compose on timeout).
            return await SubmittedFlows.RunAsync(
                flowId,
                markSaved => this.ComposeSubmitAsync(flowId, input, markSaved, ct),
                onAlreadySaved: () => this.RedirectToAction(nameof(this.Thanks)),
                onStillInFlight: () => this.RedirectToAction(nameof(this.Compose), new { flowId }),
                ct);
        }

        private async Task<IActionResult> ComposeSubmitAsync(
            Guid flowId,
            CreateDirectoryEntryReviewInputModel input,
            Action markSaved,
            CancellationToken ct)
        {
            if (!this.TryGetFlow(flowId, out var flow))
            {
                return this.BadRequest(SesssionExpiredMessage);
            }

            if (!flow.ChallengeSolved)
            {
                return this.RedirectToAction(nameof(this.VerifyCode), new { flowId });
            }

            if (await this.PgpAuthorBlockedAsync(flow.PgpFingerprint, ct))
            {
                this.cache.Remove(CacheKey(flowId));
                return this.PostingUnavailable();
            }

            input.DirectoryEntryId = flow.DirectoryEntryId;

            // The "Order amount" dropdown binds to its own single field so an empty choice stays
            // null; fold the chosen band (if any) into the suggested-tag list so it flows through
            // moderation and persistence like every other tag. Enabled/selectable + single-band
            // enforcement still happens where the tags are saved.
            if (input.SelectedMoneyBandTagId is int bandTagId)
            {
                input.SelectedReviewTagIds ??= new List<int>();
                if (!input.SelectedReviewTagIds.Contains(bandTagId))
                {
                    input.SelectedReviewTagIds.Add(bandTagId);
                }
            }

            // Repopulate the tag picker up front so every validation-error re-render below keeps the
            // tag checkboxes + amount dropdown (they'd otherwise disappear when ViewBag is empty).
            this.ViewBag.AvailableReviewTags = (await this.reviewTagRepository.ListEnabledAsync(ct))
                .Where(t => t.ReviewerSelectable)
                .ToList();

            var gateEntry = await this.directoryEntryRepository.GetByIdAsync(flow.DirectoryEntryId);
            if (gateEntry is null || gateEntry.ReviewsDisabled || gateEntry.DirectoryStatus == DirectoryStatus.Removed)
            {
                this.cache.Remove(CacheKey(flowId));
                return this.NotFound();
            }

            // Does this listing's subcategory force order-proof verification + manual moderation?
            // Re-checked here (not just in the GET) so the requirement can't be bypassed.
            var requireVerification = await this.SubcategoryRequiresVerificationAsync(gateEntry.SubCategoryId);
            this.ViewBag.RequireVerification = requireVerification;

            // Per-listing admin setting: the Verification Details box must be filled in.
            var requireDetails = gateEntry.RequireReviewVerificationDetails;
            this.ViewBag.RequireVerificationDetails = requireDetails;

            // Exchange listings offer two optional facts (processing time, confirmations).
            var showSwapFacts = ReviewSwapFacts.AppliesToCategory(gateEntry.SubCategory?.Category?.CategoryKey);
            this.ViewBag.ShowSwapFacts = showSwapFacts;

            if (!this.ModelState.IsValid)
            {
                var entry = await this.directoryEntryRepository.GetByIdAsync(flow.DirectoryEntryId);
                this.ViewBag.DirectoryEntryName = entry?.Name ?? "Listing";
                this.ViewBag.FlowId = flowId;
                this.ViewBag.PgpFingerprint = flow.PgpFingerprint;
                return this.View("Compose", input);
            }

            // One review per reviewer per listing across both paths: a member account that has
            // this key linked (proven) and already reviewed this listing is the same reviewer.
            if (await this.KeyHasMemberReviewAsync(flow.PgpFingerprint, flow.DirectoryEntryId, ct))
            {
                this.ModelState.AddModelError(string.Empty, ReviewerKeyRules.KeyAlreadyReviewedViaMemberMessage);
                this.ViewBag.DirectoryEntryName = gateEntry.Name ?? "Listing";
                this.ViewBag.FlowId = flowId;
                this.ViewBag.PgpFingerprint = flow.PgpFingerprint;
                return this.View("Compose", input);
            }

            // 🚫 Duplicate body guard — blocks the same review text from being posted twice,
            // even by the same author (same PGP fingerprint).
            var normalizedBody = UnicodeSanitizer.CleanMultiLine(input.Body);
            if (await this.directoryEntryReviewRepository.ExistsByBodyAsync(normalizedBody, null, ct))
            {
                this.ModelState.AddModelError(
                    nameof(input.Body),
                    "A review with this exact message has already been submitted. Please write something original.");

                var entry = await this.directoryEntryRepository.GetByIdAsync(flow.DirectoryEntryId);
                this.ViewBag.DirectoryEntryName = entry?.Name ?? "Listing";
                this.ViewBag.FlowId = flowId;
                this.ViewBag.PgpFingerprint = flow.PgpFingerprint;
                return this.View("Compose", input);
            }

            // When the subcategory requires verification, the order-proof URL is mandatory.
            if (requireVerification && string.IsNullOrWhiteSpace(input.OrderProof))
            {
                this.ModelState.AddModelError(
                    nameof(input.OrderProof),
                    "An order proof URL is required for reviews in this category (for example https://shop.example.com/orders/123).");

                var entry = await this.directoryEntryRepository.GetByIdAsync(flow.DirectoryEntryId);
                this.ViewBag.DirectoryEntryName = entry?.Name ?? "Listing";
                this.ViewBag.FlowId = flowId;
                this.ViewBag.PgpFingerprint = flow.PgpFingerprint;
                return this.View("Compose", input);
            }

            // Plain text only in the verification details, as in the review text.
            var detailsAreTestText = DirectoryManager.Utilities.Validation.ProbeContentRules.LooksLikeTestText(input.OrderProofContext);
            if (detailsAreTestText || DirectoryManager.Utilities.Validation.HtmlValidation.ContainsHtmlTagOrFragment(input.OrderProofContext))
            {
                this.ModelState.AddModelError(
                    nameof(input.OrderProofContext),
                    detailsAreTestText ? "This looks like test or placeholder text. Please give your real order details." : HtmlNotAllowedMessage);
                this.ViewBag.DirectoryEntryName = gateEntry.Name ?? "Listing";
                this.ViewBag.FlowId = flowId;
                this.ViewBag.PgpFingerprint = flow.PgpFingerprint;
                return this.View("Compose", input);
            }

            // When the listing requires verification details, the details box is mandatory.
            if (requireDetails && string.IsNullOrWhiteSpace(input.OrderProofContext))
            {
                this.ModelState.AddModelError(
                    nameof(input.OrderProofContext),
                    "Verification details are required for reviews of this listing (for example your receiving wallet address, or your order ID).");

                this.ViewBag.DirectoryEntryName = gateEntry.Name ?? "Listing";
                this.ViewBag.FlowId = flowId;
                this.ViewBag.PgpFingerprint = flow.PgpFingerprint;
                return this.View("Compose", input);
            }

            // Swap listings: the link must be the reviewer's own order, and the destination wallet
            // address must be given, or a moderator cannot open and confirm the order.
            if (requireVerification || requireDetails)
            {
                if (!string.IsNullOrWhiteSpace(input.OrderProof) && !ReviewOrderProofRules.LooksLikeOwnOrderLink(input.OrderProof))
                {
                    this.ModelState.AddModelError(nameof(input.OrderProof), ReviewOrderProofRules.GenericLinkMessage);
                }

                if (!ReviewOrderProofRules.ContainsWalletAddress(input.OrderProofContext))
                {
                    this.ModelState.AddModelError(nameof(input.OrderProofContext), ReviewOrderProofRules.AddressMissingMessage);
                }

                if (!this.ModelState.IsValid)
                {
                    this.ViewBag.DirectoryEntryName = gateEntry.Name ?? "Listing";
                    this.ViewBag.FlowId = flowId;
                    this.ViewBag.PgpFingerprint = flow.PgpFingerprint;
                    return this.View("Compose", input);
                }
            }

            // Order proof is optional, but if supplied it must be a URL.
            if (!TryNormalizeOrderProofUrl(input.OrderProof, out var normalizedProof))
            {
                this.ModelState.AddModelError(
                    nameof(input.OrderProof),
                    "Order proof must be one URL (for example https://shop.example.com/orders/123). Put any other links in your review text, or leave it blank if you don't have one.");

                var entry = await this.directoryEntryRepository.GetByIdAsync(flow.DirectoryEntryId);
                this.ViewBag.DirectoryEntryName = entry?.Name ?? "Listing";
                this.ViewBag.FlowId = flowId;
                this.ViewBag.PgpFingerprint = flow.PgpFingerprint;
                return this.View("Compose", input);
            }

            // When a proof URL is supplied, it must live on the REVIEWED listing itself — its own
            // clearnet domain, or its Tor/I2P address (Link / Link2 / Link3). An order page on a
            // different site (e.g. an aggregator, or another exchange) can't prove an order on this
            // one, so it is rejected. This is the same domain rule the listing submission uses.
            if (!string.IsNullOrWhiteSpace(normalizedProof))
            {
                var listingLinks = new[] { gateEntry.Link, gateEntry.Link2, gateEntry.Link3 }
                    .Where(l => !string.IsNullOrWhiteSpace(l));

                if (ReviewOrderProofRules.IsOnTestingHost(normalizedProof))
                {
                    this.ModelState.AddModelError(nameof(input.OrderProof), ReviewOrderProofRules.TestingHostMessage);
                    this.ViewBag.DirectoryEntryName = gateEntry.Name ?? "Listing";
                    this.ViewBag.FlowId = flowId;
                    this.ViewBag.PgpFingerprint = flow.PgpFingerprint;
                    return this.View("Compose", input);
                }

                if (!listingLinks.Any(l => UrlHelper.HostsRelated(normalizedProof, l)))
                {
                    var listingHost = UrlHelper.TryGetHost(gateEntry.Link);
                    this.ModelState.AddModelError(
                        nameof(input.OrderProof),
                        "The order proof URL must be on the reviewed listing's own site" +
                        (listingHost is { } lh ? $" ({lh})" : string.Empty) +
                        " — its own domain, .onion, or I2P address. A link on a different site can't verify " +
                        "an order here, so it isn't accepted.");

                    this.ViewBag.DirectoryEntryName = gateEntry.Name ?? "Listing";
                    this.ViewBag.FlowId = flowId;
                    this.ViewBag.PgpFingerprint = flow.PgpFingerprint;
                    return this.View("Compose", input);
                }
            }

            // Rating is optional in the model (it's shared with the admin form) but required here;
            // a crafted POST without it must get a form error, not a crash.
            if (input.Rating is null)
            {
                this.ModelState.AddModelError(nameof(input.Rating), "Please choose a rating from 1 to 5.");
                var ratingEntry = await this.directoryEntryRepository.GetByIdAsync(flow.DirectoryEntryId);
                this.ViewBag.DirectoryEntryName = ratingEntry?.Name ?? "Listing";
                this.ViewBag.FlowId = flowId;
                this.ViewBag.PgpFingerprint = flow.PgpFingerprint;
                return this.View("Compose", input);
            }

            // Queue-flood limits (the 2026-12-18 bot posted 20 templated reviews on one listing in
            // 20 minutes, rotating throwaway keys). A key gets one review in the moderation queue at
            // a time, and a listing takes only a few waiting reviews per day; past that the form
            // asks the reviewer to come back later. Nothing is saved.
            string? floodMessage = null;
            if (await this.directoryEntryReviewRepository.HasWaitingByAuthorFingerprintAsync(flow.PgpFingerprint, ct))
            {
                floodMessage = "This key already has a review waiting for a moderator. Please wait until it is checked before posting another.";
            }
            else if (await this.directoryEntryReviewRepository.CountWaitingForEntrySinceAsync(
                flow.DirectoryEntryId, DateTime.UtcNow.AddHours(-24), ct) >= MaxWaitingReviewsPerListingPerDay)
            {
                floodMessage = "This listing already has several reviews waiting for a moderator. Please try again later.";
            }

            if (floodMessage != null)
            {
                this.ModelState.AddModelError(string.Empty, floodMessage);
                var floodEntry = await this.directoryEntryRepository.GetByIdAsync(flow.DirectoryEntryId);
                this.ViewBag.DirectoryEntryName = floodEntry?.Name ?? "Listing";
                this.ViewBag.FlowId = flowId;
                this.ViewBag.PgpFingerprint = flow.PgpFingerprint;
                return this.View("Compose", input);
            }

            var mod = await this.moderation.EvaluateReviewAsync(input.Body, ct);

            var entity = new DirectoryEntryReview
            {
                DirectoryEntryId = flow.DirectoryEntryId,
                Rating = input.Rating!.Value,
                Body = (input.Body ?? string.Empty).Trim(),
                CreateDate = DateTime.UtcNow,
                AuthorFingerprint = flow.PgpFingerprint,
                CreatedByUserId = "automated"
            };

            if (!mod.IsValid)
            {
                // Content that can't be accepted (too short / empty / contains HTML) is a fixable
                // input error — show it on the form so the reviewer can correct and resubmit,
                // instead of silently accepting a rejected review. The flow is kept so they can retry.
                this.ModelState.AddModelError(
                    nameof(input.Body),
                    mod.ValidationErrorMessage ?? "Your review couldn't be accepted. Please revise it and try again.");

                var modEntry = await this.directoryEntryRepository.GetByIdAsync(flow.DirectoryEntryId);
                this.ViewBag.DirectoryEntryName = modEntry?.Name ?? "Listing";
                this.ViewBag.FlowId = flowId;
                this.ViewBag.PgpFingerprint = flow.PgpFingerprint;
                return this.View("Compose", input);
            }

            // Capture any order link the reviewer supplied (already validated as a URL above)
            // so it can be inspected during moderation. It is never shown publicly.
            ApplyOrderProof(entity, input.OrderProof);
            entity.OrderProofContext = NormalizeOrderProofContext(input.OrderProofContext);

            // Optional swap facts: kept only for exchange listings, and only when in range.
            entity.ProcessingMinutes = showSwapFacts ? ReviewSwapFacts.CleanMinutes(input.ProcessingMinutes) : null;
            entity.Confirmations = showSwapFacts ? ReviewSwapFacts.CleanConfirmations(input.Confirmations) : null;

            // Every review waits for a moderator (owner decision, 2026-12-18, after a bot flooded one
            // listing with templated reviews from throwaway keys). Nothing publishes on its own here,
            // whatever the key's history; the order-check approver is a separate, later step.
            entity.ModerationStatus = ReviewModerationStatus.Pending;

            var hasSuggestedTags = input.SelectedReviewTagIds is { Count: > 0 };

            await this.directoryEntryReviewRepository.AddAsync(entity, ct);
            markSaved();

            // Persist the reviewer's suggested tags. Filter to ENABLED, PUBLIC (ReviewerSelectable)
            // tags only so a crafted form can't attach a disabled or admin-only tag. They ride with
            // the review into moderation, where the admin can approve or modify the selection.
            if (input.SelectedReviewTagIds is { Count: > 0 })
            {
                var enabledTags = (await this.reviewTagRepository.ListEnabledAsync(ct))
                    .Where(t => t.ReviewerSelectable)
                    .ToDictionary(t => t.ReviewTagId);

                // Keep the reviewer's order, drop anything not enabled/public, de-dupe.
                var chosen = input.SelectedReviewTagIds
                    .Where(enabledTags.ContainsKey)
                    .Distinct()
                    .ToList();

                // Money-band tags (Under $50, $1K–5K, …) are single-select in the UI. Enforce that
                // server-side too so a crafted form can't attach two amount bands: keep only the
                // first money band chosen; all non-money-band tags are unaffected.
                var chosenTagIds = chosen
                    .Where(id => !enabledTags[id].IsMoneyBand)
                    .Concat(chosen.Where(id => enabledTags[id].IsMoneyBand).Take(1))
                    .ToArray();
                if (chosenTagIds.Length > 0)
                {
                    await this.reviewTagLinkRepository.SetTagsForReviewAsync(
                        entity.DirectoryEntryReviewId, chosenTagIds, flow.PgpFingerprint, ct);
                }
            }

            this.TempData["ReviewMessage"] = requireVerification
                ? "Thanks! Because this listing requires proof of a real order, your review is not published yet. " +
                  "A moderator will manually open the order URL you provided and independently verify that the order " +
                  "is valid and actually took place. Only after we've confirmed it will your review be approved and published."
                : (hasSuggestedTags && !mod.NeedsManualReview)
                    ? "Thanks! Because you selected tags, your review is not published yet — a moderator will review " +
                      "your tag selection (and may adjust it) before your review is approved and published."
                    : "Thanks for your review! It has been received and will be checked before it appears.";

            this.ClearCachedItems();
            this.cache.Remove(CacheKey(flowId));
            if (entity.ModerationStatus == ReviewModerationStatus.Approved)
            {
                await this.StaticPublish().EnqueueForReviewAsync(entity.DirectoryEntryReviewId, "review auto-published", ct);
            }

            return await this.RedirectToRaffleOrThanksAsync(
                entity.DirectoryEntryReviewId,
                flow.PgpFingerprint,
                ct);
        }

        [HttpGet("thanks")]
        public IActionResult Thanks() => this.View();

        // ---------------------------
        // Admin CRUD
        // ---------------------------
        [HttpGet("")]
        [Authorize(Policy = AuthorizationPolicies.AdminOnly)]
        public async Task<IActionResult> Index(int page = 1, int pageSize = 50, CancellationToken ct = default)
        {
            pageSize = Math.Clamp(pageSize, 10, 200);
            var total = await this.directoryEntryReviewRepository.CountAsync(ct);
            var totalPages = Math.Max(1, (int)Math.Ceiling(total / (double)pageSize));
            page = Math.Clamp(page, 1, totalPages);

            var items = await this.directoryEntryReviewRepository.ListAsync(page, pageSize, ct);
            return this.View(new DirectoryManager.Web.Models.Reviews.ReviewListViewModel
            {
                Items = items,
                Page = page,
                PageSize = pageSize,
                Total = total,
            });
        }

        [HttpGet("{id:int}")]
        [Authorize(Policy = AuthorizationPolicies.AdminOnly)]
        public async Task<IActionResult> Details(int id, CancellationToken ct = default)
        {
            var item = await this.directoryEntryReviewRepository.GetByIdAsync(id, ct);
            if (item is null)
            {
                return this.NotFound();
            }

            return this.View(item);
        }

        [Authorize(Policy = AuthorizationPolicies.AdminOnly)]
        [HttpGet("create")]
        public IActionResult Create() => this.View(new CreateDirectoryEntryReviewInputModel());

        [Authorize(Policy = AuthorizationPolicies.AdminOnly)]
        [HttpPost("create")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> Create(CreateDirectoryEntryReviewInputModel input, CancellationToken ct)
        {
            if (!this.ModelState.IsValid)
            {
                return this.View(input);
            }

            var normalizedBody = (input.Body ?? string.Empty).Trim();
            if (await this.directoryEntryReviewRepository.ExistsByBodyAsync(normalizedBody, null, ct))
            {
                this.ModelState.AddModelError(
                    nameof(input.Body),
                    "A review with this exact message already exists.");
                return this.View(input);
            }

            // Order proof is optional, but if supplied it must be a URL.
            if (!TryNormalizeOrderProofUrl(input.OrderProof, out var normalizedProof))
            {
                this.ModelState.AddModelError(
                    nameof(input.OrderProof),
                    "Order proof must be one URL (for example https://shop.example.com/orders/123). Leave it blank if there isn't one.");
                return this.View(input);
            }

            // A supplied proof URL must be on the reviewed listing's own site (domain / .onion / I2P) —
            // same rule as the public review flow, so this direct-create path can't bypass it.
            if (!string.IsNullOrWhiteSpace(normalizedProof))
            {
                var createEntry = await this.directoryEntryRepository.GetByIdAsync(input.DirectoryEntryId);
                var createLinks = createEntry is null
                    ? Enumerable.Empty<string?>()
                    : new[] { createEntry.Link, createEntry.Link2, createEntry.Link3 }.Where(l => !string.IsNullOrWhiteSpace(l));

                if (ReviewOrderProofRules.IsOnTestingHost(normalizedProof))
                {
                    this.ModelState.AddModelError(nameof(input.OrderProof), ReviewOrderProofRules.TestingHostMessage);
                    return this.View(input);
                }

                if (!createLinks.Any(l => UrlHelper.HostsRelated(normalizedProof, l)))
                {
                    var host = UrlHelper.TryGetHost(createEntry?.Link);
                    this.ModelState.AddModelError(
                        nameof(input.OrderProof),
                        "The order proof URL must be on the reviewed listing's own site" +
                        (host is { } h ? $" ({h})" : string.Empty) +
                        " — its own domain, .onion, or I2P address.");
                    return this.View(input);
                }
            }

            var entity = new DirectoryEntryReview
            {
                DirectoryEntryId = input.DirectoryEntryId,
                Rating = input.Rating,
                Body = (input.Body ?? string.Empty).Trim(),
                CreateDate = DateTime.UtcNow,
                ModerationStatus = ReviewModerationStatus.Pending
            };

            ApplyOrderProof(entity, input.OrderProof);
            entity.OrderProofContext = NormalizeOrderProofContext(input.OrderProofContext);
            entity.ProcessingMinutes = ReviewSwapFacts.CleanMinutes(input.ProcessingMinutes);
            entity.Confirmations = ReviewSwapFacts.CleanConfirmations(input.Confirmations);

            try
            {
                await this.directoryEntryReviewRepository.AddAsync(entity, ct);
                this.TempData["SuccessMessage"] = "Review created.";
                return this.RedirectToAction(nameof(this.Index));
            }
            catch (DbUpdateException)
            {
                this.ModelState.AddModelError(string.Empty, "Could not save the review. Please check your inputs and try again.");
                return this.View(input);
            }
            catch
            {
                this.ModelState.AddModelError(string.Empty, "An unexpected error occurred. Please try again.");
                return this.View(input);
            }
        }

        // Old edit path — now lives in ReviewModerationController.
        // Keep a redirect so any existing Edit buttons / bookmarks still work.
        [Authorize(Policy = AuthorizationPolicies.AdminOnly)]
        [HttpGet("{id:int}/edit")]
        public IActionResult Edit(int id)
            => this.RedirectToAction("Edit", "ReviewModeration", new { id });

        [Authorize(Policy = AuthorizationPolicies.AdminOnly)]
        [HttpPost("{id:int}/delete")]
        public async Task<IActionResult> Delete(int id, CancellationToken ct = default)
        {
            var item = await this.directoryEntryReviewRepository.GetByIdAsync(id, ct);
            if (item is null)
            {
                return this.NotFound();
            }

            return this.View(item);
        }

        [Authorize(Policy = AuthorizationPolicies.AdminOnly)]
        [HttpPost("{id:int}/delete/confirmed")]
        [ValidateAntiForgeryToken]
        public async Task<IActionResult> DeleteConfirmed(int id, CancellationToken ct = default)
        {
            await this.directoryEntryReviewRepository.DeleteAsync(id, ct);
            return this.RedirectToAction(nameof(this.Index));
        }

        // =========================
        // Raffle token helpers
        // =========================
        internal static string RaffleTokenCacheKey(Guid token) => $"raffle-token:{token}";

        private Guid CreateRaffleToken(int reviewId, string fingerprint)
        {
            var token = Guid.NewGuid();
            var state = new RaffleFlowState
            {
                ReviewId = reviewId,
                Fingerprint = fingerprint,
                ExpiresUtc = DateTime.UtcNow.AddMinutes(IntegerConstants.SessinExpiresMinutes)
            };

            this.cache.Set(RaffleTokenCacheKey(token), state, state.ExpiresUtc);
            return token;
        }

        /// <summary>
        /// If a raffle is currently active (enabled + within its [StartDate, EndDate] window),
        /// mint a token and send the user to the raffle address-entry page. Otherwise send them
        /// to the Thanks page so they never see a way to submit a payout address for a closed raffle.
        /// </summary>
        private async Task<IActionResult> RedirectToRaffleOrThanksAsync(
            int reviewId,
            string fingerprint,
            CancellationToken ct)
        {
            var active = await this.raffleRepository.GetActiveAsync(DateTime.UtcNow, ct);
            if (active is null)
            {
                return this.RedirectToAction(nameof(this.Thanks));
            }

            var token = this.CreateRaffleToken(reviewId, fingerprint);
            return this.RedirectToAction("Enter", "Raffle", new { token });
        }

        // =========================
        // Challenge code helpers
        // =========================
        internal static string GenerateChallengeCodeNormalized(int length)
        {
            if (length < 6)
            {
                length = 6;
            }

            Span<char> chars = stackalloc char[length];
            for (var i = 0; i < length; i++)
            {
                chars[i] = CodeAlphabet[RandomNumberGenerator.GetInt32(CodeAlphabet.Length)];
            }

            return new string(chars);
        }

        internal static string FormatChallengeCodeForHumans(string normalized)
        {
            if (string.IsNullOrWhiteSpace(normalized) || normalized.Length <= 5)
            {
                return normalized;
            }

            return normalized.Substring(0, 5) + "-" + normalized.Substring(5);
        }

        internal static string NormalizeSubmittedCode(string? input)
        {
            if (string.IsNullOrWhiteSpace(input))
            {
                return string.Empty;
            }

            var sb = new StringBuilder(input.Length);
            foreach (var ch in input.Trim().ToUpperInvariant())
            {
                if (char.IsLetterOrDigit(ch))
                {
                    sb.Append(ch);
                }
            }

            return sb.ToString();
        }

        internal static bool CodesMatchConstantTime(string submitted, string expected)
        {
            if (string.IsNullOrEmpty(submitted) || string.IsNullOrEmpty(expected))
            {
                return false;
            }

            if (submitted.Length != expected.Length)
            {
                return false;
            }

            var a = Encoding.UTF8.GetBytes(submitted);
            var b = Encoding.UTF8.GetBytes(expected);
            return CryptographicOperations.FixedTimeEquals(a, b);
        }

        // =========================
        // Flow helpers
        // =========================
        private static string CacheKey(Guid flowId) => $"review-flow:{flowId}";

        /// <summary>
        /// Order proof is optional, but when supplied it MUST be a URL. An absolute
        /// http/https URL is taken as-is; a bare domain/path (e.g. "shop.example.com/orders/123")
        /// is accepted and promoted to https://. Anything else (free text, an order id, etc.)
        /// is rejected so the caller can surface a validation error.
        /// Returns true when the value is absent (valid: nothing to store) or a valid URL,
        /// and false when a non-empty value is not a URL.
        /// </summary>
        // internal: the member review path (MemberReviewService) applies the same rule.
        internal static bool TryNormalizeOrderProofUrl(string? orderProof, out string? normalizedUrl)
        {
            normalizedUrl = null;
            var s = (orderProof ?? string.Empty).Trim();

            if (string.IsNullOrWhiteSpace(s))
            {
                return true;
            }

            // Exactly one link: no whitespace inside it and no second scheme
            // (e.g. "https://shop.example/  https://ibb.co/abc" or "a.com,https://b.com").
            if (s.Any(char.IsWhiteSpace) || CountSchemes(s) > 1)
            {
                return false;
            }

            if (Uri.TryCreate(s, UriKind.Absolute, out var uri) &&
                (uri.Scheme.Equals("http", StringComparison.OrdinalIgnoreCase) ||
                 uri.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase)))
            {
                normalizedUrl = s;
                return true;
            }

            if (!s.Contains(' ') &&
                s.Contains('.') &&
                Uri.TryCreate("https://" + s.TrimStart('/'), UriKind.Absolute, out var uri2) &&
                (uri2.Scheme.Equals("http", StringComparison.OrdinalIgnoreCase) ||
                 uri2.Scheme.Equals("https", StringComparison.OrdinalIgnoreCase)))
            {
                normalizedUrl = uri2.ToString();
                return true;
            }

            return false;
        }

        private static int CountSchemes(string s)
        {
            var count = 0;
            var i = 0;
            while ((i = s.IndexOf("://", i, StringComparison.Ordinal)) >= 0)
            {
                count++;
                i += 3;
            }

            return count;
        }

        private static void ApplyOrderProof(DirectoryEntryReview review, string? orderProof)
        {
            // Order proof is validated to be a URL before this is called, so we only
            // ever store a URL now (OrderId is no longer populated from user input).
            TryNormalizeOrderProofUrl(orderProof, out var url);
            review.OrderUrl = url;
            review.OrderId = null;
        }

        // Trims the optional verification-context free-text; null when empty so the column
        // stays NULL rather than holding an empty string.
        internal const string HtmlNotAllowedMessage = "HTML is not allowed here. Please remove any HTML tags or code and use plain text.";

        internal static string? NormalizeOrderProofContext(string? context)
        {
            var s = (context ?? string.Empty).Trim();
            return string.IsNullOrWhiteSpace(s) ? null : s;
        }

        // True when the listing's subcategory is flagged to require order-proof verification.
        private async Task<bool> SubcategoryRequiresVerificationAsync(int subCategoryId)
        {
            var sub = await this.subcategoryRepository.GetByIdAsync(subCategoryId);
            return sub?.RequireReviewVerification ?? false;
        }

        // Called only after the captcha is solved (the caller stores it).
        private static ReviewFlowState CreateFlow(int directoryEntryId)
        {
            return new ReviewFlowState
            {
                DirectoryEntryId = directoryEntryId,
                ExpiresUtc = DateTime.UtcNow.AddMinutes(IntegerConstants.SessinExpiresMinutes)
            };
        }

        // Captcha step: either the flow already exists (back button / re-display) or the visitor
        // carries the signed pre-captcha ticket minted by Begin.
        private bool TryGetFlowOrTicket(Guid flowId, string? ticket, out int directoryEntryId)
        {
            if (this.TryGetFlow(flowId, out var state))
            {
                directoryEntryId = state.DirectoryEntryId;
                return true;
            }

            return PreCaptchaFlowTicket.TryRead(this.dataProtection, FlowKind, ticket, flowId, out directoryEntryId, out _);
        }

        private Task<bool> KeyHasMemberReviewAsync(string? fingerprint, int directoryEntryId, CancellationToken ct) =>
            ReviewerKeyRules.KeyHasMemberReviewAsync(
                this.HttpContext.RequestServices.GetRequiredService<DirectoryManager.Data.DbContextInfo.ApplicationDbContext>(),
                fingerprint,
                directoryEntryId,
                ct);

        // Admin block list: a blocked key (or one linked to a member blocked from posting) can't post.
        private Task<bool> PgpAuthorBlockedAsync(string? fingerprint, CancellationToken ct) =>
            ReviewerBlocks.IsPgpAuthorBlockedAsync(
                this.HttpContext.RequestServices.GetRequiredService<DirectoryManager.Data.DbContextInfo.ApplicationDbContext>(),
                fingerprint,
                ct);

        private ViewResult PostingUnavailable() =>
            this.View("~/Views/Shared/PostingUnavailable.cshtml", ReviewerBlocks.KeyBlockedMessage);

        private bool TryGetFlow(Guid flowId, out ReviewFlowState state)
        {
            return this.cache.TryGetValue(CacheKey(flowId), out state) && state.ExpiresUtc > DateTime.UtcNow;
        }
    }
}
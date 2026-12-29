using System.Text.RegularExpressions;
using DirectoryManager.Data.Enums;
using DirectoryManager.Data.Helpers;
using DirectoryManager.Data.Models;

namespace DirectoryManager.NewsletterWatcher.Watch
{
    /// <summary>
    /// The checks code makes on the AI's picks. The issue is untrusted text, so an address is used
    /// only when the issue really links to it, and nothing already known is submitted again.
    /// </summary>
    public static class ProjectFilter
    {
        /// <summary>Why this project is not submitted, or null when it should be.</summary>
        public static string? SkipReason(FoundProject p, IReadOnlyCollection<string> issueKeys, IReadOnlyList<KnownSite> known)
        {
            if (!p.Include)
            {
                return "the AI decided against it";
            }

            if (string.IsNullOrWhiteSpace(p.Name) || !Uri.TryCreate(p.Url, UriKind.Absolute, out var uri)
                || (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps) || p.Url.Length > 500)
            {
                return "no usable name or address";
            }

            if (!SiteKey.CanBeListed(p.Url))
            {
                return "the address is a social, media or app store page, not the project's own site";
            }

            var key = SiteKey.Of(p.Url);
            if (!issueKeys.Contains(key))
            {
                return "the issue does not link to this address";
            }

            var name = NameKey(p.Name);
            var match = known.FirstOrDefault(k => k.Urls.Any(u => SiteKey.Of(u) == key))
                ?? (name.Length >= 4 ? known.FirstOrDefault(k => NameKey(k.Name) == name) : null);
            return match == null ? null : "already known: " + match.Label;
        }

        /// <summary>Known sites the issue mentions, by address or by name, as a hint for the AI.</summary>
        public static IReadOnlyList<KnownSite> MentionedIn(string text, IReadOnlyCollection<string> issueKeys, IReadOnlyList<KnownSite> known) =>
            known.Where(k => k.Urls.Any(u => issueKeys.Contains(SiteKey.Of(u)))
                || (k.Name.Length >= 5 && Regex.IsMatch(text, @"(?<!\w)" + Regex.Escape(k.Name) + @"(?!\w)", RegexOptions.IgnoreCase | RegexOptions.CultureInvariant, TimeSpan.FromSeconds(2))))
                .ToList();

        public static Submission ToSubmission(FoundProject p, NewsletterIssue issue, IReadOnlyCollection<string> issueLinks)
        {
            var link = SiteKey.Root(p.Url);
            var key = SiteKey.Of(link);

            // Only pages the issue links to, and a proof page only on the project's own site.
            var proof = issueLinks.Contains(p.ProofUrl) && SiteKey.Of(p.ProofUrl) == key && p.ProofUrl.TrimEnd('/') != link.TrimEnd('/') ? p.ProofUrl : null;
            var source = issueLinks.Contains(p.SourceCodeUrl) && SiteKey.IsCodeHost(p.SourceCodeUrl) && SiteKey.CanBeListed(p.SourceCodeUrl) ? SiteKey.Root(p.SourceCodeUrl) : null;
            var note = $"{LinkOnlySubmission.NewsletterMarker} Found in {issue.Title} ({issue.Link}). {p.Reason}";
            return new Submission
            {
                SubmissionStatus = SubmissionStatus.Pending,
                Name = Cut(p.Name.Trim(), 255),
                Link = link,
                ProofLink = proof is { Length: <= 500 } ? proof : null,
                SourceCodeLink = source ?? (SiteKey.IsCodeHost(link) ? link : null),
                NoteToAdmin = Cut(note, Submission.NoteToAdminDbMaxLength),
                DirectoryStatus = DirectoryStatus.Admitted,
                PaymentToken = Guid.NewGuid(),
                SubmittedUtc = DateTime.UtcNow,
            };
        }

        internal static string NameKey(string name) =>
            new(name.Where(char.IsLetterOrDigit).Select(char.ToLowerInvariant).ToArray());

        internal static string Cut(string s, int max) => s.Length <= max ? s : s[..(max - 1)] + "…";
    }
}

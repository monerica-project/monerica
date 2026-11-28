using System.ComponentModel;
using System.Reflection;
using System.Text.RegularExpressions;
using DirectoryManager.Data.Enums;
using DirectoryManager.Data.Models;

namespace DirectoryManager.Data.Helpers
{
    /// <summary>
    /// Rules for a listing's contact methods: which kinds exist, what a valid value looks like for
    /// each, and where (if anywhere) it links to. A link is only ever http(s), mailto, tel or xmpp;
    /// anything else is shown as plain text.
    /// </summary>
    public static partial class ContactMethodHelper
    {
        /// <summary>Rows offered on the forms, and the most a listing keeps.</summary>
        public const int MaxContacts = 8;

        /// <summary>The kinds offered in the form's list, in the order shown. "Support page" is
        /// not one of them (owner, 2026-11-26: contact methods are platforms, not site pages).</summary>
        public static readonly IReadOnlyList<ContactType> Selectable = new[]
        {
            ContactType.Email, ContactType.Telegram, ContactType.SimpleX, ContactType.Signal, ContactType.Session,
            ContactType.Matrix, ContactType.Xmpp, ContactType.Discord, ContactType.X, ContactType.Nostr,
            ContactType.WhatsApp, ContactType.Phone, ContactType.Other,
        };

        /// <summary>The name shown to people ("SimpleX", "Support page").</summary>
        public static string Label(ContactType type)
        {
            var member = typeof(ContactType).GetMember(type.ToString()).FirstOrDefault();
            return member?.GetCustomAttribute<DescriptionAttribute>()?.Description ?? type.ToString();
        }

        /// <summary>Hint shown in the value box for a kind.</summary>
        public static string Placeholder(ContactType type) => type switch
        {
            ContactType.Email => "support@example.com",
            ContactType.Telegram => "@handle or https://t.me/handle",
            ContactType.SimpleX => "https://simplex.chat/contact#... link",
            ContactType.Signal => "https://signal.me/#... link or username.01",
            ContactType.Session => "Session ID (starts with 05)",
            ContactType.Matrix => "@user:server.org or #room:server.org",
            ContactType.Xmpp => "user@server.org",
            ContactType.Discord => "https://discord.gg/invite",
            ContactType.X => "@handle or https://x.com/handle",
            ContactType.Nostr => "npub1...",
            ContactType.WhatsApp => "+1 555 123 4567",
            ContactType.Phone => "+1 555 123 4567",
            ContactType.SupportPage => "https://example.com/support",
            _ => "Link or address",
        };

        /// <summary>
        /// Cleans one value for its kind. Returns false with a reason when it cannot be right for
        /// that kind (an email without @, a support page that is not a web link, ...).
        /// </summary>
        public static bool TryNormalize(ContactType type, string? raw, out string value, out string error)
        {
            value = (raw ?? string.Empty).Trim();
            error = string.Empty;
            var name = Label(type);

            if (!Selectable.Contains(type))
            {
                error = "Choose the kind of contact.";
                return false;
            }

            if (value.Length == 0)
            {
                error = $"{name}: enter the address.";
                return false;
            }

            if (value.Length > DirectoryEntryContact.MaxValueLength || value.Any(char.IsControl) || value.Contains('<') || value.Contains('>'))
            {
                error = $"{name}: that value is not usable.";
                return false;
            }

            switch (type)
            {
                case ContactType.Email:
                    value = StripPrefix(value, "mailto:");
                    if (!EmailPattern().IsMatch(value))
                    {
                        error = "Email: enter an email address like support@example.com.";
                        return false;
                    }

                    return true;

                case ContactType.Telegram:
                    return Handle(ref value, new[] { "t.me/", "telegram.me/" }, "https://t.me/", TelegramHandle(), "Telegram: enter a handle like @name or a t.me link.", out error);

                case ContactType.X:
                    return Handle(ref value, new[] { "x.com/", "twitter.com/" }, "https://x.com/", XHandle(), "X: enter a handle like @name or an x.com link.", out error);

                case ContactType.SupportPage:
                case ContactType.Discord:
                case ContactType.SimpleX:
                    if (!IsWebLink(value))
                    {
                        error = $"{name}: enter a full link starting with https://.";
                        return false;
                    }

                    return true;

                case ContactType.Session:
                    if (!SessionId().IsMatch(value))
                    {
                        error = "Session: enter the Session ID (66 characters, starting with 05).";
                        return false;
                    }

                    value = value.ToLowerInvariant();
                    return true;

                case ContactType.Matrix:
                    if (!IsWebLink(value) && !MatrixId().IsMatch(value))
                    {
                        error = "Matrix: enter an ID like @user:server.org or #room:server.org.";
                        return false;
                    }

                    return true;

                case ContactType.Xmpp:
                    value = StripPrefix(value, "xmpp:");
                    if (!EmailPattern().IsMatch(value))
                    {
                        error = "XMPP: enter an address like user@server.org.";
                        return false;
                    }

                    return true;

                case ContactType.Nostr:
                    if (!IsWebLink(value) && !Npub().IsMatch(value) && !EmailPattern().IsMatch(value))
                    {
                        error = "Nostr: enter an npub1... key, a name@domain address or a link.";
                        return false;
                    }

                    return true;

                case ContactType.WhatsApp:
                case ContactType.Phone:
                    if (type == ContactType.WhatsApp && IsWebLink(value))
                    {
                        return true;
                    }

                    if (!PhoneNumber().IsMatch(value) || value.Count(char.IsDigit) < 6)
                    {
                        error = $"{name}: enter a phone number with its country code, like +1 555 123 4567.";
                        return false;
                    }

                    return true;

                default:
                    // Signal and Other: a link, a username or an address; shown as typed.
                    if (value.Contains("://", StringComparison.Ordinal) && !IsWebLink(value))
                    {
                        error = $"{name}: only https:// links are allowed.";
                        return false;
                    }

                    return true;
            }
        }

        /// <summary>
        /// Where a cleaned value links to, or null when it is shown as plain text. Never returns
        /// anything but an http(s), mailto, tel or xmpp address.
        /// </summary>
        public static string? Href(ContactType type, string? value)
        {
            var v = (value ?? string.Empty).Trim();
            if (v.Length == 0)
            {
                return null;
            }

            if (IsWebLink(v))
            {
                return v;
            }

            return type switch
            {
                ContactType.Email when EmailPattern().IsMatch(v) => "mailto:" + v,
                ContactType.Xmpp when EmailPattern().IsMatch(v) => "xmpp:" + v,
                ContactType.Matrix when MatrixId().IsMatch(v) => "https://matrix.to/#/" + Uri.EscapeDataString(v),
                ContactType.Nostr when Npub().IsMatch(v) => "https://njump.me/" + v,
                ContactType.Phone when PhoneNumber().IsMatch(v) => "tel:" + Digits(v),
                ContactType.WhatsApp when PhoneNumber().IsMatch(v) => "https://wa.me/" + Digits(v).TrimStart('+'),
                _ => null,
            };
        }

        /// <summary>
        /// Cleans a whole list from a form: blank rows dropped, each value normalized, duplicates
        /// removed, capped at <see cref="MaxContacts"/>. Problems are returned, one per bad row.
        /// </summary>
        public static List<ContactItem> Clean(IEnumerable<ContactItem>? items, out List<(int Row, string Error)> problems)
        {
            problems = new List<(int, string)>();
            var result = new List<ContactItem>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            int row = -1;
            foreach (var item in items ?? Enumerable.Empty<ContactItem>())
            {
                row++;
                if (item == null || string.IsNullOrWhiteSpace(item.Value))
                {
                    continue;
                }

                if (!TryNormalize(item.Type, item.Value, out var value, out var error))
                {
                    problems.Add((row, error));
                    continue;
                }

                var label = (item.Label ?? string.Empty).Trim();
                if (label.Length > DirectoryEntryContact.MaxLabelLength || label.Contains('<') || label.Contains('>'))
                {
                    problems.Add((row, $"{Label(item.Type)}: the label is too long or has characters that are not allowed."));
                    continue;
                }

                if (seen.Add((int)item.Type + "|" + value) && result.Count < MaxContacts)
                {
                    result.Add(new ContactItem { Type = item.Type, Value = value, Label = label.Length == 0 ? null : label });
                }
            }

            return result;
        }

        /// <summary>One line per contact, for comparing two lists and for showing a change.</summary>
        /// <summary>
        /// Reads the old free-text Messenger and Social fields as typed contact methods, so they are
        /// shown under the platform's own name ("Telegram", "X") instead of "Messenger"/"Social".
        /// A bare @handle is Telegram in Messenger and X in Social; an unknown link becomes "Other"
        /// labeled with its site ("Facebook", "Instagram", ...).
        /// </summary>
        public static List<ContactItem> FromLegacy(string? messenger, string? social)
        {
            var found = new List<ContactItem>();
            foreach (var (text, bare) in new[] { (messenger, ContactType.Telegram), (social, ContactType.X) })
            {
                foreach (var token in (text ?? string.Empty).Split(new[] { ' ', ',', ';', '\n', '\r', '\t', '|' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                {
                    var item = Classify(token, bare);
                    if (item != null && TryNormalize(item.Type, item.Value, out var value, out _))
                    {
                        item.Value = value;
                        found.Add(item);
                    }
                }
            }

            return found;
        }

        /// <summary>
        /// The contact methods to show for a listing: its own rows first, then anything in the old
        /// Messenger/Social fields that is not already among them. Never lists the same address twice.
        /// </summary>
        public static List<ContactItem> Merge(IEnumerable<ContactItem>? rows, string? messenger, string? social, string? email = null)
        {
            var merged = new List<ContactItem>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var emailRow = TryNormalize(ContactType.Email, email, out var cleanEmail, out _)
                ? new[] { new ContactItem { Type = ContactType.Email, Value = cleanEmail } }
                : Array.Empty<ContactItem>();
            foreach (var c in emailRow.Concat(rows ?? Enumerable.Empty<ContactItem>()).Concat(FromLegacy(messenger, social)))
            {
                if (c.Type == ContactType.SupportPage || string.IsNullOrWhiteSpace(c.Value))
                {
                    continue;
                }

                if (seen.Add(SameAddressKey(c)))
                {
                    merged.Add(c);
                }
            }

            // Same platform together: two Telegram rows sit next to each other, in the order each
            // platform first appears (owner, 2026-11-28).
            return merged.GroupBy(c => c.Type).SelectMany(g => g).ToList();
        }

        /// <summary>The first email address among the rows, or null. Kept in the listing's Email
        /// column too, which the site's own emails to listing owners are sent to.</summary>
        public static string? FirstEmail(IEnumerable<ContactItem>? rows) =>
            (rows ?? Enumerable.Empty<ContactItem>()).FirstOrDefault(c => c.Type == ContactType.Email && !string.IsNullOrWhiteSpace(c.Value))?.Value;

        /// <summary>
        /// The contact list written back into the three old columns (Email, Messenger, Social),
        /// which the site's own emails, the data feeds and search still read. The list is the
        /// source; the columns are a copy. Because the columns are part of every change-history
        /// snapshot of a listing, a changed contact method shows up in the listing's history. Each column holds what fits in 255 characters.
        /// </summary>
        public static (string? Email, string? Messenger, string? Social) Mirror(IEnumerable<ContactItem>? rows)
        {
            var list = (rows ?? Enumerable.Empty<ContactItem>()).Where(c => !string.IsNullOrWhiteSpace(c.Value)).ToList();
            static string? Join(IEnumerable<string> values, string separator)
            {
                var kept = new List<string>();
                int length = 0;
                foreach (var v in values)
                {
                    if (length + v.Length + separator.Length > 255)
                    {
                        break;
                    }

                    kept.Add(v);
                    length += v.Length + separator.Length;
                }

                return kept.Count == 0 ? null : string.Join(separator, kept);
            }

            var chat = new[] { ContactType.Telegram, ContactType.SimpleX, ContactType.Signal, ContactType.Session, ContactType.Matrix, ContactType.Xmpp, ContactType.WhatsApp, ContactType.Phone };
            var social = new[] { ContactType.X, ContactType.Discord, ContactType.Nostr, ContactType.Other };
            return (
                Join(list.Where(c => c.Type == ContactType.Email).Select(c => c.Value!), ", "),
                Join(list.Where(c => chat.Contains(c.Type)).Select(c => c.Value!), " "),
                Join(list.Where(c => social.Contains(c.Type)).Select(c => c.Value!), " "));
        }

        /// <summary>Heading for a contact on the listing page: the platform, or the label of an "Other".</summary>
        public static string Heading(ContactItem c) =>
            c.Type == ContactType.Other && !string.IsNullOrWhiteSpace(c.Label) ? c.Label!.Trim() : Label(c.Type);

        public static string Describe(ContactItem c) =>
            Label(c.Type) + ": " + (c.Value ?? string.Empty) + (string.IsNullOrWhiteSpace(c.Label) ? string.Empty : " (" + c.Label!.Trim() + ")");

        private static string SameAddressKey(ContactItem c)
        {
            var v = (c.Value ?? string.Empty).Trim().TrimEnd('/');
            foreach (var prefix in new[] { "https://", "http://", "www." })
            {
                v = StripPrefix(v, prefix);
            }

            return v;
        }

        private static ContactItem? Classify(string token, ContactType bareHandle)
        {
            var t = token.Trim().TrimEnd('.', ')');
            if (t.Length < 2)
            {
                return null;
            }

            if (t.StartsWith('@') && !t.Contains(':') && !t.Contains('.'))
            {
                return new ContactItem { Type = bareHandle, Value = t };
            }

            if (t.StartsWith("xmpp:", StringComparison.OrdinalIgnoreCase))
            {
                return new ContactItem { Type = ContactType.Xmpp, Value = t };
            }

            if (SessionId().IsMatch(t))
            {
                return new ContactItem { Type = ContactType.Session, Value = t };
            }

            if (Npub().IsMatch(t))
            {
                return new ContactItem { Type = ContactType.Nostr, Value = t };
            }

            if (MatrixId().IsMatch(t))
            {
                return new ContactItem { Type = ContactType.Matrix, Value = t };
            }

            if (!Uri.TryCreate(t.Contains("://", StringComparison.Ordinal) ? t : "https://" + t, UriKind.Absolute, out var uri)
                || (uri.Scheme != Uri.UriSchemeHttps && uri.Scheme != Uri.UriSchemeHttp) || !uri.Host.Contains('.'))
            {
                return null;
            }

            var link = uri.Scheme == Uri.UriSchemeHttp ? "https://" + t[(t.IndexOf("://", StringComparison.Ordinal) + 3)..] : (t.Contains("://", StringComparison.Ordinal) ? t : "https://" + t);
            var host = uri.Host.ToLowerInvariant();
            host = host.StartsWith("www.", StringComparison.Ordinal) ? host[4..] : host;
            ContactType? known = host switch
            {
                "t.me" or "telegram.me" => ContactType.Telegram,
                "x.com" or "twitter.com" or "mobile.twitter.com" => ContactType.X,
                "signal.me" or "signal.group" => ContactType.Signal,
                "matrix.to" => ContactType.Matrix,
                "discord.gg" or "discord.com" or "discordapp.com" => ContactType.Discord,
                "wa.me" or "api.whatsapp.com" => ContactType.WhatsApp,
                "njump.me" or "primal.net" or "snort.social" => ContactType.Nostr,
                _ when host == "simplex.chat" || host.EndsWith(".simplex.im", StringComparison.Ordinal) => ContactType.SimpleX,
                _ => null,
            };
            if (known is { } type)
            {
                return new ContactItem { Type = type, Value = link };
            }

            var site = host switch
            {
                "facebook.com" or "fb.com" or "m.facebook.com" => "Facebook",
                "instagram.com" => "Instagram",
                "youtube.com" or "youtu.be" => "YouTube",
                "linkedin.com" => "LinkedIn",
                "reddit.com" or "old.reddit.com" => "Reddit",
                "tiktok.com" => "TikTok",
                "github.com" => "GitHub",
                "bsky.app" => "Bluesky",
                "threads.net" or "threads.com" => "Threads",
                "keybase.io" => "Keybase",
                "bitcointalk.org" => "Bitcointalk",
                _ => host,
            };
            return new ContactItem { Type = ContactType.Other, Value = link, Label = site.Length <= DirectoryEntryContact.MaxLabelLength ? site : null };
        }

        private static bool Handle(ref string value, string[] hosts, string urlPrefix, Regex handlePattern, string message, out string error)
        {
            error = string.Empty;
            var v = value;
            foreach (var scheme in new[] { "https://", "http://" })
            {
                v = StripPrefix(v, scheme);
            }

            v = StripPrefix(v, "www.");
            foreach (var host in hosts)
            {
                v = StripPrefix(v, host);
            }

            v = v.TrimStart('@').TrimEnd('/');
            var cut = v.IndexOfAny(new[] { '?', '#' });
            if (cut >= 0)
            {
                v = v[..cut];
            }

            if (!handlePattern.IsMatch(v))
            {
                error = message;
                return false;
            }

            value = urlPrefix + v;
            return true;
        }

        private static string StripPrefix(string value, string prefix) =>
            value.StartsWith(prefix, StringComparison.OrdinalIgnoreCase) ? value[prefix.Length..] : value;

        private static bool IsWebLink(string value) =>
            !value.Any(char.IsWhiteSpace)
            && Uri.TryCreate(value, UriKind.Absolute, out var uri)
            && (uri.Scheme == Uri.UriSchemeHttps || uri.Scheme == Uri.UriSchemeHttp)
            && uri.Host.Contains('.', StringComparison.Ordinal);

        private static string Digits(string phone) =>
            (phone.TrimStart().StartsWith('+') ? "+" : string.Empty) + new string(phone.Where(char.IsDigit).ToArray());

        [GeneratedRegex(@"^[A-Za-z0-9._%+\-]{1,64}@[A-Za-z0-9\-]+(\.[A-Za-z0-9\-]+)+$")]
        private static partial Regex EmailPattern();

        // Telegram handles and invite paths (joinchat/x, +code).
        [GeneratedRegex(@"^(\+?[A-Za-z0-9_\-]{3,64}|joinchat/[A-Za-z0-9_\-]{5,64})$")]
        private static partial Regex TelegramHandle();

        [GeneratedRegex(@"^[A-Za-z0-9_]{1,15}$")]
        private static partial Regex XHandle();

        [GeneratedRegex(@"^05[0-9a-fA-F]{64}$")]
        private static partial Regex SessionId();

        [GeneratedRegex(@"^[@#!][^\s:]{1,200}:[A-Za-z0-9.\-]+(:\d{1,5})?$")]
        private static partial Regex MatrixId();

        [GeneratedRegex(@"^npub1[0-9a-z]{20,100}$")]
        private static partial Regex Npub();

        [GeneratedRegex(@"^\+?[0-9][0-9 ().\-]{4,24}$")]
        private static partial Regex PhoneNumber();
    }
}

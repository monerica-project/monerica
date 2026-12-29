using System.Globalization;
using System.Text;
using System.Xml;

namespace DirectoryManager.NewsletterWatcher.Watch
{
    public interface INewsletterFeed
    {
        Task<IReadOnlyList<NewsletterIssue>> ReadAsync(CancellationToken ct);
    }

    /// <summary>
    /// Reads the newsletter's public RSS feed. The feed carries every issue in full (several MB,
    /// newest first), so only the first part is downloaded; an issue cut off at the end is dropped.
    /// </summary>
    public sealed class NewsletterFeed : INewsletterFeed
    {
        private const int MaxBytes = 2 * 1024 * 1024;
        private const string ContentNs = "http://purl.org/rss/1.0/modules/content/";
        private readonly HttpClient http;
        private readonly NewsletterOptions options;

        public NewsletterFeed(HttpClient http, NewsletterOptions options)
        {
            this.http = http;
            this.options = options;
            this.http.Timeout = TimeSpan.FromSeconds(60);
            this.http.DefaultRequestHeaders.UserAgent.ParseAdd(options.UserAgent);
        }

        public async Task<IReadOnlyList<NewsletterIssue>> ReadAsync(CancellationToken ct)
        {
            using var resp = await this.http.GetAsync(this.options.FeedUrl, HttpCompletionOption.ResponseHeadersRead, ct);
            resp.EnsureSuccessStatusCode();
            await using var stream = await resp.Content.ReadAsStreamAsync(ct);
            using var ms = new MemoryStream();
            var buffer = new byte[81920];
            int read;
            while (ms.Length < MaxBytes && (read = await stream.ReadAsync(buffer, ct)) > 0)
            {
                ms.Write(buffer, 0, read);
            }

            return Parse(Encoding.UTF8.GetString(ms.GetBuffer(), 0, (int)ms.Length));
        }

        /// <summary>Every complete issue in the feed text; a cut-off tail is ignored.</summary>
        internal static IReadOnlyList<NewsletterIssue> Parse(string xml)
        {
            var issues = new List<NewsletterIssue>();
            var settings = new XmlReaderSettings { DtdProcessing = DtdProcessing.Prohibit, XmlResolver = null };
            using var reader = XmlReader.Create(new StringReader(xml.TrimStart('\uFEFF')), settings);
            string? title = null, link = null, date = null, html = null;
            var inItem = false;
            try
            {
                reader.MoveToContent();
                while (!reader.EOF)
                {
                    if (reader.NodeType == XmlNodeType.Element && reader.LocalName == "item")
                    {
                        inItem = true;
                        title = link = date = html = null;
                    }
                    else if (reader.NodeType == XmlNodeType.EndElement && reader.LocalName == "item")
                    {
                        inItem = false;
                        if (!string.IsNullOrWhiteSpace(link) && !string.IsNullOrWhiteSpace(html)
                            && DateTimeOffset.TryParse(date, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var published))
                        {
                            issues.Add(new NewsletterIssue((title ?? link).Trim(), link.Trim(), published.UtcDateTime, html));
                        }
                    }
                    else if (inItem && reader.NodeType == XmlNodeType.Element && !reader.IsEmptyElement)
                    {
                        var isPlain = reader.NamespaceURI.Length == 0;
                        var name = reader.LocalName;
                        if (isPlain && (name is "title" or "link" or "pubDate"))
                        {
                            // ReadElementContentAsString already moves past the end tag.
                            var text = reader.ReadElementContentAsString();
                            title = name == "title" ? text : title;
                            link = name == "link" ? text : link;
                            date = name == "pubDate" ? text : date;
                            continue;
                        }

                        if (name == "encoded" && reader.NamespaceURI == ContentNs)
                        {
                            html = reader.ReadElementContentAsString();
                            continue;
                        }
                    }

                    reader.Read();
                }
            }
            catch (XmlException) when (issues.Count > 0)
            {
                // The download is cut at MaxBytes on purpose: keep the complete issues.
            }

            return issues;
        }
    }
}

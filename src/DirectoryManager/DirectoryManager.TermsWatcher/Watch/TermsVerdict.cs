using System.Text.Json;

namespace DirectoryManager.TermsWatcher.Watch
{
    public sealed class TermsVerdict
    {
        public bool NeedsUpdate { get; set; }

        public string Summary { get; set; } = string.Empty;

        public List<string> Suggestions { get; set; } = new ();

        public decimal Confidence { get; set; }

        /// <summary>Corrected values per field (kyc_policy, restricted_countries, vpn_policy, tor_policy, other_restrictions); only fields that must change.</summary>
        public Dictionary<string, string> Fields { get; set; } = new (StringComparer.OrdinalIgnoreCase);

        public static TermsVerdict? TryParse(string? json)
        {
            if (string.IsNullOrWhiteSpace(json))
            {
                return null;
            }

            try
            {
                using var doc = JsonDocument.Parse(json);
                var r = doc.RootElement;
                return new TermsVerdict
                {
                    NeedsUpdate = r.GetProperty("needs_update").GetBoolean(),
                    Summary = (r.GetProperty("summary").GetString() ?? string.Empty).Trim(),
                    Suggestions = r.GetProperty("suggestions").EnumerateArray()
                        .Select(x => (x.GetString() ?? string.Empty).Trim()).Where(x => x.Length > 0).Take(8).ToList(),
                    Confidence = r.TryGetProperty("confidence", out var c) && c.TryGetDecimal(out var d) ? Math.Clamp(d, 0m, 1m) : 0m,
                    Fields = ReadFields(r),
                };
            }
            catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException)
            {
                return null;
            }
        }

        private static Dictionary<string, string> ReadFields(JsonElement root)
        {
            var fields = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (root.TryGetProperty("fields", out var f) && f.ValueKind == JsonValueKind.Object)
            {
                foreach (var p in f.EnumerateObject())
                {
                    if (p.Value.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(p.Value.GetString()))
                    {
                        fields[p.Name] = p.Value.GetString()!.Trim();
                    }
                }
            }

            return fields;
        }
    }
}

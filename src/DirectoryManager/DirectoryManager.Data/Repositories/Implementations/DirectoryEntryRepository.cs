using System.Linq.Expressions;
using DirectoryManager.Data.Constants;
using DirectoryManager.Data.DbContextInfo;
using DirectoryManager.Data.Enums;
using DirectoryManager.Data.Helpers;
using DirectoryManager.Data.Models;
using DirectoryManager.Data.Models.Reviews;
using DirectoryManager.Data.Models.TransferModels;
using DirectoryManager.Data.Repositories.Interfaces;
using DirectoryManager.Utilities.Helpers;
using Microsoft.EntityFrameworkCore;

namespace DirectoryManager.Data.Repositories.Implementations
{
    /// <summary>
    /// Repository for <see cref="DirectoryEntry"/> with eager-loading of Category,
    /// Subcategory and Tags, plus audit-trail writes.
    /// </summary>
    public class DirectoryEntryRepository : IDirectoryEntryRepository
    {
        private readonly IApplicationDbContext context;
        private readonly IDirectoryEntriesAuditRepository auditRepo;

        /// <summary>
        /// Prior vote count (m). New items are treated as if they already have
        /// this many reviews at the prior mean. Raise this to demand more
        /// evidence before an item escapes the prior; lower it to trust small
        /// samples more quickly.
        /// </summary>
        private const double RatingPriorCount = 10.0;

        /// <summary>
        /// Prior mean (C). The neutral score an unreviewed item is assumed to
        /// have. 3.0 is the midpoint of a 1–5 star scale.
        /// </summary>
        private const double RatingPriorMean = 3.0;

        private const double RatingWeight = 0.80;
        private const double FoundedAgeWeight = 0.10;
        private const double DirectoryAgeWeight = 0.10;

        // Saturating half-life: score = days / (days + K). Founding spans decades,
        // so it gets a longer half-life to differentiate; listing age is shorter-lived.
        private const double FoundedAgeHalfLifeDays = 1825.0; // ~5 years
        private const double DirectoryAgeHalfLifeDays = 730.0;  // ~2 years

        // Public search index shared across requests (see GetSearchIndexAsync).
        private static readonly TimeSpan SearchIndexMaxAge = TimeSpan.FromMinutes(10);
        private static volatile CachedSearchIndex? cachedSearchIndex;

        /// <summary>
        /// Initializes a new instance of the <see cref="DirectoryEntryRepository"/> class.
        /// </summary>
        public DirectoryEntryRepository(
            IApplicationDbContext context,
            IDirectoryEntriesAuditRepository auditRepo)
        {
            this.context = context ?? throw new ArgumentNullException(nameof(context));
            this.auditRepo = auditRepo ?? throw new ArgumentNullException(nameof(auditRepo));
        }

        public Task<List<IdNameOption>> GetFeaturableForSubcategoryAsync(int subCategoryId) =>
            this.FeaturableOptionsAsync(e =>
                e.SubCategoryId == subCategoryId ||
                this.context.DirectoryEntryAdditionalSubcategories.Any(a =>
                    a.DirectoryEntryId == e.DirectoryEntryId && a.SubCategoryId == subCategoryId));

        public Task<List<IdNameOption>> GetFeaturableForCategoryAsync(int categoryId) =>
            this.FeaturableOptionsAsync(e =>
                (e.SubCategory != null && e.SubCategory.CategoryId == categoryId) ||
                this.context.DirectoryEntryAdditionalSubcategories.Any(a =>
                    a.DirectoryEntryId == e.DirectoryEntryId && a.SubCategory!.CategoryId == categoryId));

        public async Task<DirectoryEntry?> GetByIdAsync(int directoryEntryId)
        {
            return await this.BaseQuery()
                .FirstOrDefaultAsync(de => de.DirectoryEntryId == directoryEntryId)
                .ConfigureAwait(false);
        }

        public async Task<DirectoryEntry?> GetBySubCategoryAndKeyAsync(
            int subCategoryId,
            string directoryEntryKey)
        {
            return await this.BaseQuery()
                .FirstOrDefaultAsync(de =>
                    de.SubCategoryId == subCategoryId
                    && de.DirectoryEntryKey == directoryEntryKey)
                .ConfigureAwait(false);
        }

        public async Task<DirectoryEntry?> GetByKey(string directoryEntryKey)
        {
            return await this.BaseQuery()
                .FirstOrDefaultAsync(de => de.DirectoryEntryKey == directoryEntryKey)
                .ConfigureAwait(false);
        }

        public async Task<DirectoryEntry?> GetByLinkAsync(string link)
        {
            return await this.BaseQuery()
                .FirstOrDefaultAsync(de => de.Link == link)
                .ConfigureAwait(false);
        }

        public async Task<List<DirectoryEntry>> AdminSearchAsync(string query, int take = 200)
        {
            var q = NormalizeAdminQuery(query);
            if (q.Length == 0)
            {
                return new List<DirectoryEntry>();
            }

            int? id = int.TryParse(q, out var n) ? n : null;
            var matches = await this.BaseQuery()
                .AsNoTracking()
                .Where(e =>
                    (id != null && e.DirectoryEntryId == id) ||
                    e.Name.ToLower().Contains(q) ||
                    e.DirectoryEntryKey.ToLower().Contains(q) ||
                    e.Link.ToLower().Contains(q) ||
                    (e.Link2 != null && e.Link2.ToLower().Contains(q)) ||
                    (e.Link3 != null && e.Link3.ToLower().Contains(q)) ||
                    (e.LinkA != null && e.LinkA.ToLower().Contains(q)) ||
                    (e.Link2A != null && e.Link2A.ToLower().Contains(q)) ||
                    (e.Link3A != null && e.Link3A.ToLower().Contains(q)))
                .Take(Math.Max(take * 3, take))
                .ToListAsync()
                .ConfigureAwait(false);

            // Rank: id / exact name, then name starts with it, then name contains it, then link-only matches.
            int Rank(DirectoryEntry e)
            {
                var name = e.Name.ToLowerInvariant();
                return e.DirectoryEntryId == id || name == q ? 0
                    : name.StartsWith(q, StringComparison.Ordinal) ? 1
                    : name.Contains(q, StringComparison.Ordinal) ? 2
                    : 3;
            }

            return matches
                .OrderBy(Rank)
                .ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase)
                .Take(take)
                .ToList();
        }

        /// <summary>"https://www.Example.com/" → "example.com"; plain text is just trimmed and lower-cased.</summary>
        public static string NormalizeAdminQuery(string? query)
        {
            var q = (query ?? string.Empty).Trim().ToLowerInvariant();
            foreach (var prefix in new[] { "https://", "http://" })
            {
                if (q.StartsWith(prefix, StringComparison.Ordinal))
                {
                    q = q[prefix.Length..];
                }
            }

            if (q.StartsWith("www.", StringComparison.Ordinal))
            {
                q = q[4..];
            }

            return q.TrimEnd('/');
        }

        public async Task<DirectoryEntry?> GetByNameAsync(string name)
        {
            return await this.BaseQuery()
                .FirstOrDefaultAsync(de => de.Name == name)
                .ConfigureAwait(false);
        }

        public async Task<DirectoryEntry?> GetByNameAndSubcategoryAsync(string name, int subcategoryId)
        {
            return await this.BaseQuery()
                .FirstOrDefaultAsync(de => de.Name == name && de.SubCategoryId == subcategoryId)
                .ConfigureAwait(false);
        }

        public async Task<IEnumerable<DirectoryEntry>> GetAllowableAdvertisers()
        {
            return await this.BaseQuery()
                .Where(de =>
                    de.DirectoryStatus == DirectoryStatus.Admitted ||
                    de.DirectoryStatus == DirectoryStatus.Verified)
                .OrderBy(de => de.Name)
                .ToListAsync()
                .ConfigureAwait(false);
        }

        public async Task<IEnumerable<DirectoryEntry>> GetAllAsync()
        {
            return await this.BaseQuery()
                .OrderBy(de => de.Name)
                .ToListAsync()
                .ConfigureAwait(false);
        }

        public async Task CreateAsync(DirectoryEntry entry)
        {
            if (entry is null)
            {
                throw new ArgumentNullException(nameof(entry));
            }

            try
            {
                await this.context.DirectoryEntries.AddAsync(entry)
                    .ConfigureAwait(false);
                await this.context.SaveChangesAsync()
                    .ConfigureAwait(false);
                await this.WriteToAuditLogAsync(entry)
                    .ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                throw new Exception(StringConstants.DBErrorMessage, ex);
            }
        }

        public async Task UpdateAsync(DirectoryEntry entry)
        {
            ArgumentNullException.ThrowIfNull(entry);

            var existing = await this.context.DirectoryEntries
                .FirstOrDefaultAsync(e => e.DirectoryEntryId == entry.DirectoryEntryId)
                .ConfigureAwait(false);

            if (existing is null)
            {
                return;
            }

            existing.Name = entry.Name;
            existing.DirectoryEntryKey = entry.DirectoryEntryKey;
            existing.Link = entry.Link;
            existing.LinkA = entry.LinkA;
            existing.Link2 = entry.Link2;
            existing.Link2A = entry.Link2A;
            existing.Link3 = entry.Link3;
            existing.Link3A = entry.Link3A;
            existing.ProofLink = entry.ProofLink;
            existing.VideoLink = entry.VideoLink;
            existing.SourceCodeLink = entry.SourceCodeLink;
            existing.DirectoryStatus = entry.DirectoryStatus;
            existing.Description = entry.Description;
            existing.StreetAddress = entry.StreetAddress;
            existing.City = entry.City;
            existing.StateRegion = entry.StateRegion;
            existing.PostalCode = entry.PostalCode;
            existing.Processor = entry.Processor;
            existing.Note = entry.Note;
            existing.Email = entry.Email;
            existing.Messenger = entry.Messenger;
            existing.Social = entry.Social;
            existing.SubCategoryId = entry.SubCategoryId;
            existing.FoundedDate = entry.FoundedDate;
            existing.UpdateDate = DateTime.UtcNow;
            existing.UpdatedByUserId = entry.UpdatedByUserId;
            existing.PgpKey = entry.PgpKey;
            existing.CountryCode = entry.CountryCode;
            existing.Liquidity = entry.Liquidity;
            existing.RateType = entry.RateType;
            existing.SiteJavaScript = entry.SiteJavaScript;
            existing.RestrictedCountries = entry.RestrictedCountries;
            existing.VpnPolicy = entry.VpnPolicy;
            existing.TorPolicy = entry.TorPolicy;
            existing.OtherRestrictions = entry.OtherRestrictions;
            existing.KycPolicy = entry.KycPolicy;
            existing.DirectoryBadge = entry.DirectoryBadge;
            existing.ReviewsDisabled = entry.ReviewsDisabled;
            existing.RequireReviewVerificationDetails = entry.RequireReviewVerificationDetails;
            existing.ReviewEmailNotificationsEnabled = entry.ReviewEmailNotificationsEnabled;
            existing.ReviewEmailNotificationsEnabledUtc = entry.ReviewEmailNotificationsEnabledUtc;

            try
            {
                this.context.DirectoryEntries.Update(existing);
                await this.context.SaveChangesAsync()
                    .ConfigureAwait(false);
                await this.WriteToAuditLogAsync(existing)
                    .ConfigureAwait(false);
            }
            catch (Exception ex)
            {
                throw new Exception(StringConstants.DBErrorMessage, ex);
            }
        }

        public async Task SetAdminNotesAsync(int directoryEntryId, string? adminNotes)
        {
            var notes = string.IsNullOrWhiteSpace(adminNotes) ? null : adminNotes.Trim();

            await this.context.DirectoryEntries
                .Where(e => e.DirectoryEntryId == directoryEntryId)
                .ExecuteUpdateAsync(s => s.SetProperty(e => e.AdminNotes, notes))
                .ConfigureAwait(false);
        }

        public async Task DeleteAsync(int directoryEntryId)
        {
            var toRemove = await this.context.DirectoryEntries
                .FindAsync(directoryEntryId)
                .ConfigureAwait(false);

            if (toRemove != null)
            {
                this.context.DirectoryEntries.Remove(toRemove);
                await this.context.SaveChangesAsync()
                    .ConfigureAwait(false);
            }
        }

        public async Task<List<DirectoryEntrySitemapRow>> GetSitemapEntriesAsync(CancellationToken ct = default)
        {
            return await this.context.DirectoryEntries
                .AsNoTracking()
                .Where(e => e.DirectoryStatus != DirectoryStatus.Removed)
                .Select(e => new DirectoryEntrySitemapRow
                {
                    DirectoryEntryId = e.DirectoryEntryId,
                    DirectoryEntryKey = e.DirectoryEntryKey,
                    DirectoryStatus = e.DirectoryStatus,
                    CreateDate = e.CreateDate,
                    UpdateDate = e.UpdateDate,
                    CountryCode = e.CountryCode,
                    SubCategoryId = e.SubCategoryId
                })
                .ToListAsync(ct);
        }

        public async Task<PagedResult<DirectoryEntry>> SearchIncludingRemovedAsync(string query, int page, int pageSize)
        {
            page = Math.Max(1, page);
            pageSize = Math.Clamp(pageSize, 10, 50);

            query = (query ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(query))
            {
                return new PagedResult<DirectoryEntry>
                {
                    Page = page,
                    PageSize = pageSize,
                    TotalCount = 0,
                    Items = new List<DirectoryEntry>()
                };
            }

            var ranked = await this.RankSearchAsync(query, includeRemoved: true).ConfigureAwait(false);

            int total = ranked.Count;

            var items = ranked
                .Skip(PagingHelper.Skip(page, pageSize))
                .Take(PagingHelper.Take(pageSize))
                .ToList();

            return new PagedResult<DirectoryEntry>
            {
                Page = page,
                PageSize = pageSize,
                TotalCount = total,
                Items = items
            };
        }

        public async Task<List<CountryCountRow>> GetActiveCountryCountsForSitemapAsync(CancellationToken ct = default)
        {
            var activeStatuses = new[]
            {
                DirectoryStatus.Admitted,
                DirectoryStatus.Verified,
                DirectoryStatus.Scam,
                DirectoryStatus.Questionable
            };

            return await this.context.DirectoryEntries
                .AsNoTracking()
                .Where(e =>
                    activeStatuses.Contains(e.DirectoryStatus) &&
                    !string.IsNullOrWhiteSpace(e.CountryCode))
                .GroupBy(e => e.CountryCode!.Trim().ToUpper())
                .Select(g => new CountryCountRow
                {
                    CountryCode = g.Key,
                    Count = g.Count()
                })
                .ToListAsync(ct);
        }

        public async Task<IEnumerable<DirectoryEntry>> GetAllBySubCategoryIdAsync(int subCategoryId)
        {
            return await this.ActiveQuery()
                .Where(e => e.SubCategoryId == subCategoryId)
                .OrderBy(e => e.Name)
                .ToListAsync()
                .ConfigureAwait(false);
        }

        public DateTime GetLastRevisionDate()
        {
            var latestCreate = this.context.DirectoryEntries
                .Max(e => (DateTime?)e.CreateDate) ?? DateTime.MinValue;
            var latestUpdate = this.context.DirectoryEntries
                .Max(e => e.UpdateDate) ?? DateTime.MinValue;

            return latestCreate > latestUpdate
                ? latestCreate
                : latestUpdate;
        }

        public async Task<IEnumerable<DirectoryEntry>> GetNewestRevisions(int count)
        {
            return await this.ActiveQuery()
                .Where(e => e.UpdateDate.HasValue)
                .OrderByDescending(e => e.UpdateDate)
                .Take(count)
                .ToListAsync()
                .ConfigureAwait(false);
        }

        public async Task<IEnumerable<DirectoryEntry>> GetNewestAdditions(int count)
        {
            var ids = await this.context.DirectoryEntries
                .Where(x => x.DirectoryStatus != DirectoryStatus.Removed)
                .AsNoTracking()
                .OrderByDescending(e => e.CreateDate)
                .Take(count)
                .Select(e => e.DirectoryEntryId)
                .ToListAsync()
                .ConfigureAwait(false);

            if (ids.Count == 0)
            {
                return Array.Empty<DirectoryEntry>();
            }

            var entries = await this.BaseQuery()
                .AsNoTracking()
                .Where(e => ids.Contains(e.DirectoryEntryId))
                .ToListAsync()
                .ConfigureAwait(false);

            return entries
                .OrderByDescending(e => e.CreateDate)
                .ToList();
        }

        public async Task<IEnumerable<GroupedDirectoryEntry>> GetNewestAdditionsGrouped(
            int pageSize,
            int pageNumber)
        {
            var page = await this.ActiveQuery()
                .OrderByDescending(e => e.CreateDate)
                .Skip(PagingHelper.Skip(pageNumber, pageSize))
                .Take(PagingHelper.Take(pageSize))
                .ToListAsync()
                .ConfigureAwait(false);

            return this.GroupByDate(page);
        }

        public async Task<IEnumerable<GroupedDirectoryEntry>> GetNewestAdditionsGrouped(
            int numberOfDays)
        {
            var cutoffDates = await this.ActiveQuery()
                .Select(e => e.CreateDate.Date)
                .Distinct()
                .OrderByDescending(d => d)
                .Take(numberOfDays)
                .ToListAsync()
                .ConfigureAwait(false);

            var all = await this.ActiveQuery()
                .ToListAsync()
                .ConfigureAwait(false);

            var filtered = all
                .Where(e => cutoffDates.Contains(e.CreateDate.Date))
                .ToList();

            return this.GroupByDate(filtered);
        }

        public async Task<IEnumerable<DirectoryEntry>> GetAllActiveEntries()
        {
            return await this.ActiveQuery()
                .OrderBy(e => e.Name)
                .ToListAsync()
                .ConfigureAwait(false);
        }

        public async Task<int> TotalActive()
        {
            return await this.ActiveQuery().CountAsync()
                .ConfigureAwait(false);
        }

        public async Task<Dictionary<int, DateTime>> GetLastModifiedDatesBySubCategoryAsync()
        {
            var list = await this.context.DirectoryEntries
                .GroupBy(e => e.SubCategoryId)
                .Select(g => new
                {
                    SubCategoryId = g.Key,
                    LastModified = g.Max(x => x.UpdateDate ?? x.CreateDate)
                })
                .ToListAsync()
                .ConfigureAwait(false);

            var result = list.ToDictionary(x => x.SubCategoryId, x => x.LastModified);

            // A listing shown via an additional subcategory changes that page too.
            var extra = await this.context.DirectoryEntryAdditionalSubcategories
                .Select(a => new
                {
                    a.SubCategoryId,
                    Row = a.UpdateDate ?? a.CreateDate,
                    Entry = a.DirectoryEntry.UpdateDate ?? a.DirectoryEntry.CreateDate
                })
                .ToListAsync()
                .ConfigureAwait(false);

            foreach (var x in extra)
            {
                var last = x.Row > x.Entry ? x.Row : x.Entry;
                if (!result.TryGetValue(x.SubCategoryId, out var cur) || last > cur)
                {
                    result[x.SubCategoryId] = last;
                }
            }

            return result;
        }

        public async Task<IEnumerable<DirectoryEntry>> GetActiveEntriesByStatusAsync(
            DirectoryStatus status)
        {
            return await this.BaseQuery()
                .Where(e => e.DirectoryStatus == status)
                .OrderBy(e => e.Name)
                .ToListAsync()
                .ConfigureAwait(false);
        }

        public async Task<MonthlyDirectoryEntries> GetEntriesCreatedForPreviousMonthWithMonthKeyAsync()
        {
            var now = DateTime.UtcNow;
            var start = new DateTime(now.Year, now.Month, 1).AddMonths(-1);
            var end = start.AddMonths(1);

            var entries = await this.ActiveQuery()
                .Where(e => e.CreateDate >= start && e.CreateDate < end)
                .OrderBy(e => e.CreateDate)
                .ToListAsync()
                .ConfigureAwait(false);

            return new MonthlyDirectoryEntries
            {
                MonthKey = start.ToString(Common.Constants.StringConstants.YearMonth),
                Entries = entries
            };
        }

        public async Task<WeeklyDirectoryEntries> GetEntriesCreatedForPreviousWeekWithWeekKeyAsync()
        {
            var now = DateTime.UtcNow;
            int daysSinceMon = (int)now.DayOfWeek == 0 ? 6 : (int)now.DayOfWeek - 1;
            var startOfWeek = now.Date.AddDays(-daysSinceMon - 7);
            var endOfWeek = startOfWeek.AddDays(7);

            var entries = await this.ActiveQuery()
                .Where(e => e.CreateDate >= startOfWeek && e.CreateDate < endOfWeek)
                .OrderByDescending(e => e.CreateDate)
                .ToListAsync()
                .ConfigureAwait(false);

            return new WeeklyDirectoryEntries
            {
                WeekStartDate = startOfWeek.ToString(Common.Constants.StringConstants.DateFormat),
                Entries = entries
            };
        }

        /// <inheritdoc/>
        public async Task<IEnumerable<DirectoryEntry>> GetActiveEntriesBySubcategoryAsync(int subCategoryId)
        {
            try
            {
                var mains = await this.ActiveQuery()
                    .Where(e => e.SubCategoryId == subCategoryId)
                    .ToListAsync()
                    .ConfigureAwait(false);

                var extras = await this.LoadAdditionalSubcategoryCopiesAsync(a => a.SubCategoryId == subCategoryId, excludeUnknown: true)
                    .ConfigureAwait(false);

                return mains.Concat(extras).OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToList();
            }
            catch (Exception ex)
            {
                throw new Exception(ex.Message, ex.InnerException);
            }
        }

        /// <inheritdoc/>
        public async Task<IEnumerable<DirectoryEntry>> GetActiveEntriesByCategoryAsync(int categoryId)
        {
            var mains = await this.ActiveQuery()
                .Where(e => e.SubCategory!.CategoryId == categoryId)
                .ToListAsync()
                .ConfigureAwait(false);

            var extras = await this.LoadAdditionalSubcategoryCopiesAsync(a => a.SubCategory.CategoryId == categoryId, excludeUnknown: true)
                .ConfigureAwait(false);

            // One row per business: used for "at least N listings" thresholds, so a listing that
            // is in several subcategories of this category must not count more than once.
            var mainIds = mains.Select(e => e.DirectoryEntryId).ToHashSet();
            var extrasNotInMain = extras
                .Where(e => !mainIds.Contains(e.DirectoryEntryId))
                .GroupBy(e => e.DirectoryEntryId)
                .Select(g => g.First());

            return mains.Concat(extrasNotInMain).OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase).ToList();
        }

        /// <inheritdoc/>
        public async Task<IEnumerable<DirectoryEntry>> GetAllEntitiesAndPropertiesAsync()
        {
            return await this.BaseQuery()
                .OrderBy(e => e.Name)
                .ToListAsync()
                .ConfigureAwait(false);
        }

        public async Task<PagedResult<DirectoryEntry>> ListEntriesByCategoryAsync(int categoryId, int page, int pageSize)
        {
            var mains = await this.context.DirectoryEntries
                .Include(e => e.SubCategory)
                .ThenInclude(sc => sc.Category)
                .Where(e =>
                    e.DirectoryStatus != DirectoryStatus.Removed &&
                    (e.SubCategory != null &&
                    e.SubCategory.CategoryId == categoryId))
                .ToListAsync();

            // Listings shown in this category through an additional subcategory, with that
            // subcategory's name/links/description, grouped under that subcategory.
            var extras = await this.LoadAdditionalSubcategoryCopiesAsync(a => a.SubCategory.CategoryId == categoryId, excludeUnknown: false);

            // Scam listings stay out of the browse lists; search and their own page still show them.
            var all = mains.Concat(extras)
                .Where(e => e.DirectoryStatus != DirectoryStatus.Scam)
                .OrderBy(e => e.SubCategory?.Name, StringComparer.OrdinalIgnoreCase)
                .ThenBy(e => e.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();

            return new PagedResult<DirectoryEntry>
            {
                TotalCount = all.Count,
                Items = all.Skip(PagingHelper.Skip(page, pageSize)).Take(PagingHelper.Take(pageSize)).ToList()
            };
        }

        public async Task<Dictionary<int, int>> GetCategoryEntryCountsAsync()
        {
            var counts = await this.context.DirectoryEntries
                .Where(e => e.DirectoryStatus != DirectoryStatus.Removed)
                .GroupBy(e => e.SubCategory.CategoryId)
                .Select(g => new
                {
                    CategoryId = g.Key,
                    Count = g.Count()
                })
                .ToDictionaryAsync(x => x.CategoryId, x => x.Count);

            var extra = await this.context.DirectoryEntryAdditionalSubcategories
                .Where(a => a.DirectoryEntry.DirectoryStatus != DirectoryStatus.Removed)
                .GroupBy(a => a.SubCategory.CategoryId)
                .Select(g => new { CategoryId = g.Key, Count = g.Count() })
                .ToListAsync();

            foreach (var x in extra)
            {
                counts[x.CategoryId] = counts.GetValueOrDefault(x.CategoryId) + x.Count;
            }

            return counts;
        }

        public async Task<Dictionary<int, int>> GetSubcategoryEntryCountsAsync()
        {
            var counts = await this.context.DirectoryEntries
                .Where(de => de.DirectoryStatus != DirectoryStatus.Removed)
                .GroupBy(de => de.SubCategoryId)
                .Select(g => new
                {
                    SubCategoryId = g.Key,
                    Count = g.Count()
                })
                .ToDictionaryAsync(g => g.SubCategoryId, g => g.Count);

            var extra = await this.context.DirectoryEntryAdditionalSubcategories
                .Where(a => a.DirectoryEntry.DirectoryStatus != DirectoryStatus.Removed)
                .GroupBy(a => a.SubCategoryId)
                .Select(g => new { SubCategoryId = g.Key, Count = g.Count() })
                .ToListAsync();

            foreach (var x in extra)
            {
                counts[x.SubCategoryId] = counts.GetValueOrDefault(x.SubCategoryId) + x.Count;
            }

            return counts;
        }

        public async Task<PagedResult<DirectoryEntry>> GetActiveEntriesBySubcategoryPagedAsync(
            int subCategoryId,
            int page,
            int pageSize)
        {
            var mains = await this.context.DirectoryEntries
                .Where(e => e.SubCategoryId == subCategoryId
                            && e.DirectoryStatus != DirectoryStatus.Removed)
                .ToListAsync();

            // Listings shown here through an additional subcategory, with that row's overrides.
            var extras = await this.LoadAdditionalSubcategoryCopiesAsync(a => a.SubCategoryId == subCategoryId, excludeUnknown: false);

            // Scam listings stay out of the browse lists; search and their own page still show them.
            var all = mains.Concat(extras)
                .Where(e => e.DirectoryStatus != DirectoryStatus.Scam)
                .OrderBy(e => e.Name, StringComparer.OrdinalIgnoreCase)
                .ToList();

            return new PagedResult<DirectoryEntry>
            {
                TotalCount = all.Count,
                Items = all.Skip(PagingHelper.Skip(page, pageSize)).Take(PagingHelper.Take(pageSize)).ToList()
            };
        }

        public async Task<IReadOnlyList<DirectoryEntryUrl>> GetAllIdsAndUrlsAsync()
        {
            var inactive = new[] { DirectoryStatus.Removed, DirectoryStatus.Unknown };

            return await this.context.DirectoryEntries
                .AsNoTracking()
                .Where(e => !inactive.Contains(e.DirectoryStatus))
                .OrderBy(e => e.DirectoryEntryId)
                .Select(e => new DirectoryEntryUrl
                {
                    DirectoryEntryId = e.DirectoryEntryId,
                    Link = e.Link
                })
                .ToListAsync()
                .ConfigureAwait(false);
        }

        public async Task<int> CountByCategoryAsync(int categoryId)
        {
            // Distinct listings in the category, whether there by their main subcategory or by one
            // (or several) additional subcategories — each business counts once.
            return await this.context.DirectoryEntries
                .Where(de => de.DirectoryStatus != DirectoryStatus.Removed &&
                    (de.SubCategory.CategoryId == categoryId ||
                     de.AdditionalSubcategories.Any(a => a.SubCategory.CategoryId == categoryId)))
                .CountAsync();
        }

        public async Task<int> CountBySubcategoryAsync(int subCategoryId)
        {
            return await this.context.DirectoryEntries
                .Where(e => e.SubCategoryId == subCategoryId && e.DirectoryStatus != DirectoryStatus.Removed)
                .CountAsync()
                + await this.context.DirectoryEntryAdditionalSubcategories
                .Where(a => a.SubCategoryId == subCategoryId && a.DirectoryEntry.DirectoryStatus != DirectoryStatus.Removed)
                .CountAsync();
        }

        public async Task<PagedResult<CountryWithCount>> ListActiveCountriesWithCountsPagedAsync(int page, int pageSize)
        {
            if (page < 1)
            {
                page = 1;
            }

            if (pageSize < 1)
            {
                pageSize = 10;
            }

            var grouped = await this.context.DirectoryEntries
                .Where(e =>
                    (e.DirectoryStatus == DirectoryStatus.Verified
                  || e.DirectoryStatus == DirectoryStatus.Admitted
                  || e.DirectoryStatus == DirectoryStatus.Questionable
                  || e.DirectoryStatus == DirectoryStatus.Scam)
                         && !string.IsNullOrWhiteSpace(e.CountryCode))
                .GroupBy(e => e.CountryCode!.Trim().ToUpper())
                .Select(g => new { Code = g.Key, Count = g.Count() })
                .ToListAsync();

            if (grouped.Count == 0)
            {
                return new PagedResult<CountryWithCount> { TotalCount = 0, Items = new List<CountryWithCount>() };
            }

            var countries = CountryHelper.GetCountries();
            var items = grouped
                .Where(x => countries.ContainsKey(x.Code))
                .Select(x =>
                {
                    var name = countries[x.Code];
                    var key = StringHelpers.UrlKey(name);
                    return new CountryWithCount { Code = x.Code, Name = name, Key = key, Count = x.Count };
                })
                .OrderByDescending(x => x.Count)
                .ThenBy(x => x.Name)
                .ToList();

            int total = items.Count;
            var pageItems = items.Skip(PagingHelper.Skip(page, pageSize)).Take(PagingHelper.Take(pageSize)).ToList();

            return new PagedResult<CountryWithCount>
            {
                TotalCount = total,
                Items = pageItems
            };
        }

        public async Task<PagedResult<DirectoryEntry>> ListActiveEntriesByCountryPagedAsync(string countryCode, int page, int pageSize)
        {
            if (page < 1)
            {
                page = 1;
            }

            if (pageSize < 1)
            {
                pageSize = 10;
            }

            var code = (countryCode ?? "").Trim().ToUpperInvariant();

            var q = this.context.DirectoryEntries
                .Include(e => e.SubCategory)
                .ThenInclude(sc => sc.Category)
                .Where(e =>
                    (e.DirectoryStatus == DirectoryStatus.Verified
                  || e.DirectoryStatus == DirectoryStatus.Admitted
                  || e.DirectoryStatus == DirectoryStatus.Questionable
                  || e.DirectoryStatus == DirectoryStatus.Scam)
                 && e.CountryCode != null
                 && e.CountryCode.ToUpper() == code)
                .OrderBy(e => e.Name);

            var total = await q.CountAsync();
            var items = await q.Skip(PagingHelper.Skip(page, pageSize)).Take(PagingHelper.Take(pageSize)).ToListAsync();

            return new PagedResult<DirectoryEntry> { TotalCount = total, Items = items };
        }

        public async Task<List<IdNameOption>> ListCategoryOptionsAsync()
        {
            var cats = await this.BaseQuery()
                .AsNoTracking()
                .Where(e => e.SubCategory != null && e.SubCategory.Category != null)
                .Select(e => new { e.SubCategory!.Category!.CategoryId, e.SubCategory.Category.Name })
                .Distinct()
                .OrderBy(x => x.Name)
                .ToListAsync()
                .ConfigureAwait(false);

            return cats.Select(x => new IdNameOption { Id = x.CategoryId, Name = x.Name }).ToList();
        }

        public async Task<List<IdNameOption>> ListSubCategoryOptionsAsync(int categoryId)
        {
            var subs = await this.BaseQuery()
                .AsNoTracking()
                .Where(e => e.SubCategory != null && e.SubCategory.CategoryId == categoryId)
                .Select(e => new { e.SubCategory!.SubCategoryId, e.SubCategory.Name })
                .Distinct()
                .OrderBy(x => x.Name)
                .ToListAsync()
                .ConfigureAwait(false);

            return subs.Select(x => new IdNameOption { Id = x.SubCategoryId, Name = x.Name }).ToList();
        }

        public async Task<Dictionary<int, DirectoryEntry>> GetByIdsAsync(IEnumerable<int> ids)
        {
            var list = (ids ?? Enumerable.Empty<int>())
                .Where(x => x > 0)
                .Distinct()
                .ToList();

            if (list.Count == 0)
            {
                return new Dictionary<int, DirectoryEntry>();
            }

            var rows = await this.context.DirectoryEntries
                .AsNoTracking()
                .Where(d => list.Contains(d.DirectoryEntryId))
                .Select(d => new DirectoryEntry
                {
                    DirectoryEntryKey = d.DirectoryEntryKey,
                    DirectoryEntryId = d.DirectoryEntryId,
                    Name = d.Name,
                    Link = d.Link,
                    DirectoryStatus = d.DirectoryStatus,
                    CreateDate = d.CreateDate,
                    SubCategoryId = d.SubCategoryId,
                    SubCategory = d.SubCategory == null ? null : new Subcategory
                    {
                        SubCategoryId = d.SubCategory.SubCategoryId,
                        CategoryId = d.SubCategory.CategoryId,
                        Name = d.SubCategory.Name,
                        SubCategoryKey = d.SubCategory.SubCategoryKey,
                        Category = d.SubCategory.Category == null ? null : new Category
                        {
                            CategoryId = d.SubCategory.Category.CategoryId,
                            Name = d.SubCategory.Category.Name,
                            CategoryKey = d.SubCategory.Category.CategoryKey
                        }
                    }
                })
                .ToListAsync()
                .ConfigureAwait(false);

            return rows.ToDictionary(x => x.DirectoryEntryId, x => x);
        }

        public async Task<PagedResult<DirectoryEntry>> SearchAsync(string term, int page, int pageSize)
        {
            if (string.IsNullOrWhiteSpace(term))
            {
                return new PagedResult<DirectoryEntry>();
            }

            var ranked = await this.RankSearchAsync(term, includeRemoved: false).ConfigureAwait(false);

            int total = ranked.Count;
            var items = ranked
                .Skip(PagingHelper.Skip(page, pageSize))
                .Take(PagingHelper.Take(pageSize))
                .ToList();

            return new PagedResult<DirectoryEntry> { TotalCount = total, Items = items };
        }

        public async Task<DirectorySearchEngine.Correction?> SuggestSearchCorrectionAsync(string query)
        {
            if (string.IsNullOrWhiteSpace(query))
            {
                return null;
            }

            var index = await this.GetSearchIndexAsync().ConfigureAwait(false);
            return DirectorySearchEngine.SuggestCorrection(index, query);
        }

        public async Task<List<string>> ListActiveCountryCodesAsync(CancellationToken ct = default)
        {
            return await this.context.DirectoryEntries
                .AsNoTracking()
                .Where(e =>
                    (e.DirectoryStatus == DirectoryStatus.Verified
                  || e.DirectoryStatus == DirectoryStatus.Admitted
                  || e.DirectoryStatus == DirectoryStatus.Questionable
                  || e.DirectoryStatus == DirectoryStatus.Scam)
                    && !string.IsNullOrWhiteSpace(e.CountryCode))
                .Select(e => e.CountryCode!.Trim().ToUpper())
                .Distinct()
                .OrderBy(code => code)
                .ToListAsync(ct)
                .ConfigureAwait(false);
        }

        public async Task<PagedResult<DirectoryEntry>> SearchNonRemovedAsync(string query, int page, int pageSize)
        {
            if (TryParseAuthorOnlyQuery(query, out var authorTerm))
            {
                return await this.SearchByAuthorPostsAsync(authorTerm, page, pageSize, includeRemoved: false)
                    .ConfigureAwait(false);
            }

            page = Math.Max(1, page);
            pageSize = Math.Clamp(pageSize, 10, 50);

            query = (query ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(query))
            {
                return new PagedResult<DirectoryEntry>
                {
                    Page = page,
                    PageSize = pageSize,
                    TotalCount = 0,
                    Items = new List<DirectoryEntry>()
                };
            }

            var result = await this.SearchAsync(query, page, pageSize).ConfigureAwait(false);
            result.Page = page;
            result.PageSize = pageSize;

            if (result.TotalCount == 0)
            {
                var authorFallback = await this.SearchByAuthorPostsAsync(
                    authorQuery: query,
                    page: page,
                    pageSize: pageSize,
                    includeRemoved: false,
                    ct: CancellationToken.None).ConfigureAwait(false);

                if (authorFallback.TotalCount > 0)
                {
                    return authorFallback;
                }
            }

            return result;
        }

        public async Task<PagedResult<DirectoryEntry>> FilterAsync(DirectoryFilterQuery q)
        {
            q ??= new DirectoryFilterQuery();

            int page = q.Page < 1 ? 1 : q.Page;
            int pageSize = q.PageSize < 1 ? 10 : q.PageSize;

            var statuses = GetStatusesOrDefault(q);
            var baseQ = this.BuildFilterBaseQuery(q, statuses);

            List<int> orderedIds;
            int total;

            if (q.Sort == DirectoryFilterSort.TopRated)
            {
                // Trust ranking: blended in memory (EF can't translate the grouped
                // aggregate + computed-score sort in one SQL statement).
                orderedIds = await this.BuildTopRatedOrderedIdsAsync(baseQ, q.SponsoredEntryIds).ConfigureAwait(false);
                total = orderedIds.Count;
                orderedIds = orderedIds
                    .Skip(PagingHelper.Skip(page, pageSize))
                    .Take(PagingHelper.Take(pageSize))
                    .ToList();
            }
            else
            {
                var pageIdsQ = this.BuildFilterPageIdsQuery(baseQ, q.Sort);
                total = await this.GetFilterTotalAsync(baseQ, q.Sort).ConfigureAwait(false);
                orderedIds = await pageIdsQ
                    .Skip(PagingHelper.Skip(page, pageSize))
                    .Take(PagingHelper.Take(pageSize))
                    .ToListAsync()
                    .ConfigureAwait(false);
            }

            if (orderedIds.Count == 0)
            {
                return new PagedResult<DirectoryEntry> { TotalCount = total, Items = new List<DirectoryEntry>() };
            }

            var items = await this.LoadEntriesByIdsPreservingOrderAsync(orderedIds).ConfigureAwait(false);
            items = await this.ShowAsInFilteredSubcategoryAsync(items, q).ConfigureAwait(false);

            return new PagedResult<DirectoryEntry>
            {
                TotalCount = total,
                Items = items
            };
        }

        // Lower number = higher placement. Verified first, then Admitted,
        // then Questionable, then Scam, then anything else.
        private static int StatusTierRank(DirectoryStatus status) => status switch
        {
            DirectoryStatus.Verified => 0,
            DirectoryStatus.Admitted => 1,
            DirectoryStatus.Questionable => 2,
            DirectoryStatus.Scam => 3,
            _ => 4,
        };

        /// <summary>
        /// Computes the trust-ranked id list in memory.
        ///   trust = (BayesianRating / 5) * 0.70   // weighted rating
        ///         +  foundedAgeScore      * 0.20   // age since FoundedDate
        ///         +  directoryAgeScore    * 0.10   // age since listed on Monerica (CreateDate)
        ///   foundedAgeScore   = foundedDays / (foundedDays + FoundedAgeHalfLifeDays)
        ///   directoryAgeScore = dirDays     / (dirDays     + DirectoryAgeHalfLifeDays)
        /// When FoundedDate is null it falls back to CreateDate, so an entry is never
        /// penalised purely for missing founding data. Within each status tier, entries
        /// with real reviews above the prior mean (3.0) are floated ahead of unrated
        /// entries, so a well-rated entry can't be leapfrogged on the age terms alone.
        /// </summary>
        private async Task<List<int>> BuildTopRatedOrderedIdsAsync(
            IQueryable<DirectoryEntry> baseQ,
            HashSet<int>? sponsoredIds = null)
        {
            // 1) lightweight candidate projection — translatable
            var candidates = await baseQ
                .Select(e => new { e.DirectoryEntryId, e.CreateDate, e.FoundedDate, e.DirectoryStatus })
                .ToListAsync()
                .ConfigureAwait(false);

            if (candidates.Count == 0)
            {
                return new List<int>();
            }

            // 2) rated aggregate (only entries with approved ratings) — translatable on its own
            var rated = await this.BuildRatedAggregate(baseQ)
                .Select(r => new { r.DirectoryEntryId, r.BayesianScore, r.ReviewCount })
                .ToListAsync()
                .ConfigureAwait(false);

            var ratedById = rated.ToDictionary(x => x.DirectoryEntryId, x => x);

            var nowUtc = DateTime.UtcNow;

            return candidates
                .Select(c =>
                {
                    ratedById.TryGetValue(c.DirectoryEntryId, out var ra);
                    double bayes = ra != null ? ra.BayesianScore : RatingPriorMean;
                    int reviewCount = ra != null ? ra.ReviewCount : 0;

                    // Directory age: time listed on Monerica.
                    double dirDays = (nowUtc - c.CreateDate).TotalDays;
                    if (dirDays < 0)
                    {
                        dirDays = 0;
                    }

                    // Founded age: time since the business was founded. Fall back to the
                    // listing date when FoundedDate is unknown (DateOnly? -> DateTime).
                    DateTime foundedAnchor = c.FoundedDate.HasValue
                        ? c.FoundedDate.Value.ToDateTime(TimeOnly.MinValue)
                        : c.CreateDate;
                    double foundedDays = (nowUtc - foundedAnchor).TotalDays;
                    if (foundedDays < 0)
                    {
                        foundedDays = 0;
                    }

                    double directoryAgeScore = dirDays / (dirDays + DirectoryAgeHalfLifeDays);
                    double foundedAgeScore = foundedDays / (foundedDays + FoundedAgeHalfLifeDays);

                    double trust =
                        ((bayes / 5.0) * RatingWeight)
                        + (foundedAgeScore * FoundedAgeWeight)
                        + (directoryAgeScore * DirectoryAgeWeight);

                    // 0 = has real reviews AND scores above the neutral prior (3.0);
                    // 1 = unrated, or rated at/below the prior. Class 0 sorts ahead of
                    // class 1 within the same status tier.
                    int ratingClass = (reviewCount > 0 && bayes > RatingPriorMean) ? 0 : 1;

                    return new
                    {
                        c.DirectoryEntryId,
                        c.CreateDate,
                        Tier = StatusTierRank(c.DirectoryStatus),
                        RatingClass = ratingClass,
                        Trust = trust,
                        ReviewCount = reviewCount,
                    };
                })
                .OrderBy(x => x.Tier) // Verified → Admitted → Questionable → Scam
                .ThenBy(x => x.RatingClass) // rated >3.0 ahead of unrated within the tier
                .ThenByDescending(x => x.Trust) // blended 70/20/10 trust
                .ThenByDescending(x => x.ReviewCount)
                .ThenByDescending(x => x.CreateDate)
                .ThenByDescending(x => x.DirectoryEntryId)
                .Select(x => x.DirectoryEntryId)
                .ToList();
        }

        public async Task<PagedResult<DirectoryEntry>> SearchByAuthorPostsAsync(
            string authorQuery,
            int page,
            int pageSize,
            bool includeRemoved = false,
            CancellationToken ct = default)
        {
            page = Math.Max(1, page);
            pageSize = Math.Clamp(pageSize, 10, 50);

            authorQuery = (authorQuery ?? string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(authorQuery))
            {
                return new PagedResult<DirectoryEntry>
                {
                    Page = page,
                    PageSize = pageSize,
                    TotalCount = 0,
                    Items = new List<DirectoryEntry>()
                };
            }

            var n = NormalizeAuthorSearch(authorQuery);
            IQueryable<DirectoryEntryReview> ReviewAuthorFilter(IQueryable<DirectoryEntryReview> q) =>
            q.Where(r =>
                r.AuthorFingerprint != null && r.AuthorFingerprint != "" &&
                (
                    EF.Functions.ILike(r.AuthorFingerprint, n.Pattern) ||
                    (n.RootPattern != null && EF.Functions.ILike(r.AuthorFingerprint, n.RootPattern)) ||
                    (n.CompactPattern != null && EF.Functions.ILike(r.AuthorFingerprint.Replace(" ", ""), n.CompactPattern))));

            IQueryable<DirectoryEntryReviewComment> ReplyAuthorFilter(IQueryable<DirectoryEntryReviewComment> q) =>
                q.Where(c =>
                    c.AuthorFingerprint != null && c.AuthorFingerprint != "" &&
                    (
                        EF.Functions.ILike(c.AuthorFingerprint, n.Pattern) ||
                        (n.RootPattern != null && EF.Functions.ILike(c.AuthorFingerprint, n.RootPattern)) ||
                        (n.CompactPattern != null && EF.Functions.ILike(c.AuthorFingerprint.Replace(" ", ""), n.CompactPattern))));

            var entryFilter = this.context.DirectoryEntries.AsNoTracking().AsQueryable();
            if (!includeRemoved)
            {
                entryFilter = entryFilter.Where(e => e.DirectoryStatus != DirectoryStatus.Removed);
            }

            var reviewsActivity =
                from r in ReviewAuthorFilter(this.context.DirectoryEntryReviews.AsNoTracking())
                join e in entryFilter on r.DirectoryEntryId equals e.DirectoryEntryId
                where r.ModerationStatus == ReviewModerationStatus.Approved
                group r by r.DirectoryEntryId into g
                select new { EntryId = g.Key, Last = g.Max(x => x.CreateDate) };

            var repliesActivity =
                from c in ReplyAuthorFilter(this.context.DirectoryEntryReviewComments.AsNoTracking())
                join r in this.context.DirectoryEntryReviews.AsNoTracking()
                    on c.DirectoryEntryReviewId equals r.DirectoryEntryReviewId
                join e in entryFilter on r.DirectoryEntryId equals e.DirectoryEntryId
                where c.ModerationStatus == ReviewModerationStatus.Approved
                      && r.ModerationStatus == ReviewModerationStatus.Approved
                group c by r.DirectoryEntryId into g
                select new { EntryId = g.Key, Last = g.Max(x => x.UpdateDate ?? x.CreateDate) };

            var merged =
                from x in reviewsActivity.Concat(repliesActivity)
                group x by x.EntryId into g
                select new { EntryId = g.Key, Last = g.Max(z => z.Last) };

            int total = await merged.CountAsync(ct).ConfigureAwait(false);
            if (total == 0)
            {
                return new PagedResult<DirectoryEntry>
                {
                    Page = page,
                    PageSize = pageSize,
                    TotalCount = 0,
                    Items = new List<DirectoryEntry>()
                };
            }

            var pageIds = await merged
                .OrderByDescending(x => x.Last)
                .ThenByDescending(x => x.EntryId)
                .Skip(PagingHelper.Skip(page, pageSize))
                .Take(PagingHelper.Take(pageSize))
                .Select(x => x.EntryId)
                .ToListAsync(ct)
                .ConfigureAwait(false);

            var items = await this.LoadEntriesByIdsPreservingOrderAsync(pageIds).ConfigureAwait(false);

            return new PagedResult<DirectoryEntry>
            {
                Page = page,
                PageSize = pageSize,
                TotalCount = total,
                Items = items
            };
        }

        private sealed record CachedSearchIndex(DirectorySearchEngine.SearchIndex Index, string Fingerprint);

        private sealed record AuthorSearchTerm(
            string Term,
            string Pattern,
            string? RootPattern,
            string Compact,
            string? CompactPattern);

        private static AuthorSearchTerm NormalizeAuthorSearch(string q)
        {
            var term = (q ?? string.Empty).Trim().ToLowerInvariant();
            var pattern = $"%{EscapeLike(term)}%";

            string? rootPattern = null;
            if (term.EndsWith("s") && term.Length > 3)
            {
                var root = term[..^1];
                rootPattern = $"%{EscapeLike(root)}%";
            }

            var compact = new string(term.Where(char.IsLetterOrDigit).ToArray());
            string? compactPattern = string.IsNullOrEmpty(compact) ? null : $"%{EscapeLike(compact)}%";

            return new AuthorSearchTerm(term, pattern, rootPattern, compact, compactPattern);
        }

        private static bool TryParseAuthorOnlyQuery(string q, out string authorTerm)
        {
            authorTerm = string.Empty;
            q = (q ?? string.Empty).Trim();

            if (q.StartsWith("author:", StringComparison.OrdinalIgnoreCase) ||
                q.StartsWith("by:", StringComparison.OrdinalIgnoreCase) ||
                q.StartsWith("user:", StringComparison.OrdinalIgnoreCase) ||
                q.StartsWith("fp:", StringComparison.OrdinalIgnoreCase))
            {
                var idx = q.IndexOf(':');
                authorTerm = idx >= 0 ? q[(idx + 1) ..].Trim() : string.Empty;
                return !string.IsNullOrWhiteSpace(authorTerm);
            }

            if (q.StartsWith("@", StringComparison.Ordinal))
            {
                authorTerm = q[1..].Trim();
                return !string.IsNullOrWhiteSpace(authorTerm);
            }

            return false;
        }

        private static List<DirectoryStatus> GetStatusesOrDefault(DirectoryFilterQuery q)
        {
            return (q.Statuses is { Count: > 0 })
                ? q.Statuses.Distinct().ToList()
                : new List<DirectoryStatus> { DirectoryStatus.Admitted, DirectoryStatus.Verified };
        }

        private IQueryable<DirectoryEntry> BuildFilterBaseQuery(DirectoryFilterQuery q, List<DirectoryStatus> statuses)
        {
            var baseQ = this.context.DirectoryEntries.AsNoTracking().AsQueryable();

            // Status filter
            baseQ = baseQ.Where(e => statuses.Contains(e.DirectoryStatus));

            // Country filter
            if (!string.IsNullOrWhiteSpace(q.Country))
            {
                var code = q.Country.Trim().ToUpperInvariant();
                baseQ = baseQ.Where(e => e.CountryCode != null && e.CountryCode.ToUpper() == code);
            }

            // KYC Policy filter (checkbox list — any of the selected policies).
            // "Not Stated" (the NotStated member / null column) is selectable and matches
            // entries with no recorded policy.
            if (q.KycPolicies is { Count: > 0 })
            {
                bool includeNotStated = q.KycPolicies.Contains(KycPolicy.NotStated);
                var realPolicies = q.KycPolicies.Where(k => k != KycPolicy.NotStated).ToList();
                baseQ = baseQ.Where(e =>
                    (e.KycPolicy != null && realPolicies.Contains(e.KycPolicy.Value))
                    || (includeNotStated && (e.KycPolicy == null || e.KycPolicy == KycPolicy.NotStated)));
            }

            // Website JavaScript filter (checkbox list — any of the selected answers).
            if (q.SiteJavaScripts is { Count: > 0 })
            {
                var jsValues = q.SiteJavaScripts.Select(v => v.Normalize()).ToList();
                if (jsValues.Contains(SiteJavaScript.Optional))
                {
                    jsValues.Add(SiteJavaScript.NotRequired);
                }

                baseQ = baseQ.Where(e => jsValues.Contains(e.SiteJavaScript));
            }

            // Cloudflare filter (tick Yes and/or No; listings not checked yet match neither).
            if (q.Cloudflares is { Count: > 0 })
            {
                var cfValues = q.Cloudflares.Where(v => v.IsShown()).Distinct().ToList();
                if (cfValues.Count > 0)
                {
                    baseQ = baseQ.Where(e => cfValues.Contains(e.Cloudflare));
                }
            }

            // Liquidity filter (checkbox list — any of the selected liquidity sources).
            if (q.Liquidities is { Count: > 0 })
            {
                var liquidities = q.Liquidities;
                baseQ = baseQ.Where(e => liquidities.Contains(e.Liquidity));
            }

            // Rate type filter: "Fixed" also matches exchanges offering both, same for "Float".
            if (q.RateTypes is { Count: > 0 })
            {
                var wanted = new List<RateType>();
                if (q.RateTypes.Contains(RateType.Fixed)) { wanted.Add(RateType.Fixed); wanted.Add(RateType.FixedAndFloat); }
                if (q.RateTypes.Contains(RateType.Float)) { wanted.Add(RateType.Float); wanted.Add(RateType.FixedAndFloat); }
                if (q.RateTypes.Contains(RateType.FixedAndFloat)) { wanted.Add(RateType.FixedAndFloat); }
                baseQ = baseQ.Where(e => wanted.Contains(e.RateType));
            }

            // Only listings with at least one approved "Valid Order" review.
            if (q.VerifiedOrders)
            {
                baseQ = baseQ.Where(e => this.context.DirectoryEntryReviews.Any(r =>
                    r.DirectoryEntryId == e.DirectoryEntryId
                    && r.ModerationStatus == ReviewModerationStatus.Approved
                    && r.ReviewTags.Any(t => t.ReviewTag.Slug == ReviewTagSlugs.ValidOrder)));
            }

            // Has Video
            if (q.HasVideo)
            {
                baseQ = baseQ.Where(e => !string.IsNullOrWhiteSpace(e.VideoLink));
            }

            // Open source = has a source code link
            if (q.HasSourceCode)
            {
                baseQ = baseQ.Where(e => e.SourceCodeLink != null && e.SourceCodeLink.Trim() != "");
            }

            // Has Tor (.onion)
            if (q.HasTor)
            {
                const string onionExtension = ".onion";
                baseQ = baseQ.Where(e =>
                    (e.Link2 ?? "").Contains(onionExtension) ||
                    (e.Link3 ?? "").Contains(onionExtension));
            }

            // Has i2p (.i2p)
            if (q.HasI2p)
            {
                const string i2pExtension = ".i2p";
                baseQ = baseQ.Where(e =>
                    (e.Link2 ?? "").Contains(i2pExtension) ||
                    (e.Link3 ?? "").Contains(i2pExtension));
            }

            // Category/Subcategory
            if (q.CategoryId is > 0)
            {
                int catId = q.CategoryId.Value;
                baseQ = baseQ.Where(e =>
                    (e.SubCategory != null && e.SubCategory.CategoryId == catId) ||
                    e.AdditionalSubcategories.Any(a => a.SubCategory.CategoryId == catId));

                if (q.SubCategoryId is > 0)
                {
                    int subId = q.SubCategoryId.Value;
                    baseQ = baseQ.Where(e =>
                        e.SubCategoryId == subId ||
                        e.AdditionalSubcategories.Any(a => a.SubCategoryId == subId));
                }
            }

            // Tags: must include ALL selected tags
            ApplyTagFilter(ref baseQ, q);

            ApplySearchFilter(ref baseQ, q);

            return baseQ;
        }

        private static void ApplySearchFilter(ref IQueryable<DirectoryEntry> baseQ, DirectoryFilterQuery q)
        {
            var term = (q.SearchTerm ?? string.Empty).Trim();
            if (term.Length == 0)
            {
                return;
            }

            // EF Core translates Contains to SQL LIKE '%term%'. Case-insensitivity
            // follows the database collation (SQL Server default is CI).
            var like = $"%{EscapeLike(term)}%";

            baseQ = baseQ.Where(e =>
                EF.Functions.ILike(e.Name, like) ||
                (e.Description != null && EF.Functions.ILike(e.Description, like)) ||
                (e.SubCategory != null && EF.Functions.ILike(e.SubCategory.Name, like)) ||
                (e.SubCategory != null && e.SubCategory.Category != null && EF.Functions.ILike(e.SubCategory.Category.Name, like)) ||
                e.EntryTags.Any(et => et.Tag != null && EF.Functions.ILike(et.Tag.Name, like)));
        }

        private static void ApplyTagFilter(ref IQueryable<DirectoryEntry> baseQ, DirectoryFilterQuery q)
        {
            if (q.TagIds is not { Count: > 0 })
            {
                return;
            }

            var tagIds = q.TagIds
                .Where(x => x > 0)
                .Distinct()
                .ToList();

            if (tagIds.Count == 0)
            {
                return;
            }

            baseQ = baseQ.Where(e =>
                e.EntryTags
                 .Where(et => tagIds.Contains(et.TagId))
                 .Select(et => et.TagId)
                 .Distinct()
                 .Count() == tagIds.Count);
        }

        /// <summary>
        /// Builds the rated aggregate query using a Bayesian weighted average:
        ///   BayesianScore = (Σ ratings + m × C) / (count + m)
        /// where m = <see cref="RatingPriorCount"/> and C = <see cref="RatingPriorMean"/>.
        /// This prevents a single 5★ review from outranking items with many high ratings.
        /// </summary>
        private IQueryable<RatedAggRow> BuildRatedAggregate(IQueryable<DirectoryEntry> baseQ)
        {
            var approvedRatings = this.context.DirectoryEntryReviews
                .AsNoTracking()
                .Where(r => r.ModerationStatus == ReviewModerationStatus.Approved && r.Rating.HasValue);

            return
                from e in baseQ
                join r in approvedRatings on e.DirectoryEntryId equals r.DirectoryEntryId
                group r by new { e.DirectoryEntryId, e.CreateDate } into g
                select new RatedAggRow
                {
                    DirectoryEntryId = g.Key.DirectoryEntryId,
                    CreateDate = g.Key.CreateDate,
                    AvgRating = g.Average(x => x.Rating!.Value),
                    ReviewCount = g.Count(),

                    // Bayesian weighted average — computed in SQL by EF Core.
                    // Pulls low-review-count items toward the prior mean (3.0),
                    // so volume of evidence is required to achieve a high rank.
                    BayesianScore =
                        (g.Sum(x => (double)x.Rating!.Value) + (RatingPriorCount * RatingPriorMean))
                        / (g.Count() + RatingPriorCount)
                };
        }

        private IQueryable<int> BuildFilterPageIdsQuery(IQueryable<DirectoryEntry> baseQ, DirectoryFilterSort sort)
        {
            if (sort == DirectoryFilterSort.Newest)
            {
                return baseQ
                    .OrderByDescending(e => e.CreateDate)
                    .ThenByDescending(e => e.DirectoryEntryId)
                    .Select(e => e.DirectoryEntryId);
            }

            if (sort == DirectoryFilterSort.Oldest)
            {
                return baseQ
                    .OrderBy(e => e.CreateDate)
                    .ThenBy(e => e.DirectoryEntryId)
                    .Select(e => e.DirectoryEntryId);
            }

            if (sort == DirectoryFilterSort.FoundedDateNewest)
            {
                return baseQ
                    .OrderByDescending(e => e.FoundedDate.HasValue)
                    .ThenByDescending(e => e.FoundedDate)
                    .ThenByDescending(e => e.CreateDate)
                    .ThenByDescending(e => e.DirectoryEntryId)
                    .Select(e => e.DirectoryEntryId);
            }

            if (sort == DirectoryFilterSort.FoundedDateOldest)
            {
                return baseQ
                    .OrderByDescending(e => e.FoundedDate.HasValue)
                    .ThenBy(e => e.FoundedDate)
                    .ThenBy(e => e.CreateDate)
                    .ThenBy(e => e.DirectoryEntryId)
                    .Select(e => e.DirectoryEntryId);
            }

            if (sort == DirectoryFilterSort.NameAsc)
            {
                return baseQ
                    .OrderBy(e => e.Name.ToLower())
                    .ThenBy(e => e.DirectoryEntryId)
                    .Select(e => e.DirectoryEntryId);
            }

            if (sort == DirectoryFilterSort.NameDesc)
            {
                return baseQ
                    .OrderByDescending(e => e.Name.ToLower())
                    .ThenByDescending(e => e.DirectoryEntryId)
                    .Select(e => e.DirectoryEntryId);
            }

            if (sort == DirectoryFilterSort.RecentlyUpdated)
            {
                return baseQ
                    .OrderByDescending(e => e.UpdateDate.HasValue)
                    .ThenByDescending(e => e.UpdateDate)
                    .ThenByDescending(e => e.CreateDate)
                    .ThenByDescending(e => e.DirectoryEntryId)
                    .Select(e => e.DirectoryEntryId);
            }

            if (sort == DirectoryFilterSort.LeastRecentlyUpdated)
            {
                return baseQ
                    .OrderByDescending(e => e.UpdateDate.HasValue)
                    .ThenBy(e => e.UpdateDate)
                    .ThenBy(e => e.CreateDate)
                    .ThenBy(e => e.DirectoryEntryId)
                    .Select(e => e.DirectoryEntryId);
            }

            // Rating-aware aggregate (Bayesian weighted score). Reused by TopRated,
            // HighestRating and LowestRating. Only contains entries that have at least
            // one approved rating.
            IQueryable<RatedAggRow> ratedAgg = this.BuildRatedAggregate(baseQ);

            // -------------------------------------------------------------
            // TopRated (default): a blended "trust" score.
            //   trust = BayesianRating(0..5 normalised to 0..1) * 0.5
            //         +  AgeScore(0..1)                          * 0.5
            // Rating and age are weighted roughly equally. Unrated entries use
            // the Bayesian prior mean (so they sort as a middling ~3.0-rated
            // item, not last), and still appear — nothing is hidden.
            // Sponsored entries are NOT pinned; they rank purely on trust and
            // are only styled differently in the view.
            // AgeScore uses a smooth saturating curve: months / (months + K).
            // With K = 24, a 2-year-old service reaches ~0.5 age score, a
            // 6-year-old ~0.75 — diminishing returns, so age never dominates.
            // -------------------------------------------------------------
            if (sort == DirectoryFilterSort.TopRated)
            {
                IQueryable<RatedAggRow> ratedForTrust = this.BuildRatedAggregate(baseQ);
                var nowUtc = DateTime.UtcNow;

                var joined =
                    from e in baseQ
                    join ra in ratedForTrust
                        on e.DirectoryEntryId equals ra.DirectoryEntryId into gj
                    from ra in gj.DefaultIfEmpty()
                    let dirDays = (nowUtc - e.CreateDate).TotalDays
                    let foundedDays = e.FoundedDate.HasValue
                        ? (nowUtc - e.FoundedDate.Value.ToDateTime(TimeOnly.MinValue)).TotalDays
                        : (nowUtc - e.CreateDate).TotalDays
                    let bayes = ra != null ? ra.BayesianScore : RatingPriorMean
                    let directoryAgeScore = dirDays / (dirDays + DirectoryAgeHalfLifeDays)
                    let foundedAgeScore = foundedDays / (foundedDays + FoundedAgeHalfLifeDays)
                    let trust = ((bayes / 5.0) * RatingWeight)
                              + (foundedAgeScore * FoundedAgeWeight)
                              + (directoryAgeScore * DirectoryAgeWeight)
                    select new
                    {
                        e.DirectoryEntryId,
                        e.CreateDate,
                        Trust = trust,
                        ReviewCount = ra != null ? ra.ReviewCount : 0,
                    };

                return joined
                    .OrderByDescending(x => x.Trust)
                    .ThenByDescending(x => x.ReviewCount)
                    .ThenByDescending(x => x.CreateDate)
                    .ThenByDescending(x => x.DirectoryEntryId)
                    .Select(x => x.DirectoryEntryId);
            }

            if (sort == DirectoryFilterSort.HighestRating)
            {
                return ratedAgg
                    .OrderByDescending(x => x.BayesianScore) // weighted: volume of evidence matters
                    .ThenByDescending(x => x.ReviewCount) // more reviews wins ties
                    .ThenByDescending(x => x.AvgRating) // raw average as final tie-break
                    .ThenByDescending(x => x.CreateDate)
                    .ThenByDescending(x => x.DirectoryEntryId)
                    .Select(x => x.DirectoryEntryId);
            }

            // LowestRating
            return ratedAgg
                .OrderBy(x => x.BayesianScore) // weighted
                .ThenByDescending(x => x.ReviewCount) // more reviews wins ties
                .ThenBy(x => x.AvgRating) // raw average as final tie-break
                .ThenBy(x => x.CreateDate)
                .ThenBy(x => x.DirectoryEntryId)
                .Select(x => x.DirectoryEntryId);
        }

        private sealed class RatedAggRow
        {
            public int DirectoryEntryId { get; init; }
            public DateTime CreateDate { get; init; }
            public double AvgRating { get; init; }
            public int ReviewCount { get; init; }
            public double BayesianScore { get; init; }
        }

        private async Task<int> GetFilterTotalAsync(IQueryable<DirectoryEntry> baseQ, DirectoryFilterSort sort)
        {
            if (sort is DirectoryFilterSort.HighestRating or DirectoryFilterSort.LowestRating)
            {
                var approvedRatings = this.context.DirectoryEntryReviews
                    .AsNoTracking()
                    .Where(r => r.ModerationStatus == ReviewModerationStatus.Approved && r.Rating.HasValue);

                return await (from e in baseQ
                              join r in approvedRatings on e.DirectoryEntryId equals r.DirectoryEntryId
                              select e.DirectoryEntryId)
                    .Distinct()
                    .CountAsync()
                    .ConfigureAwait(false);
            }

            return await baseQ.CountAsync().ConfigureAwait(false);
        }

        private async Task<List<DirectoryEntry>> LoadEntriesByIdsPreservingOrderAsync(List<int> pageIds)
        {
            var items = await this.BaseQuery()
                .AsNoTracking()
                .Where(e => pageIds.Contains(e.DirectoryEntryId))
                .ToListAsync()
                .ConfigureAwait(false);

            var order = pageIds
                .Select((id, idx) => new { id, idx })
                .ToDictionary(x => x.id, x => x.idx);

            return items
                .OrderBy(e => order[e.DirectoryEntryId])
                .ToList();
        }

        /// <summary>
        /// Base query including SubCategory→Category and EntryTags→Tag.
        /// </summary>
        private async Task<List<DirectoryEntry>> RankSearchAsync(string query, bool includeRemoved)
        {
            if (includeRemoved)
            {
                // Admin/duplicate lookups: rare, so built fresh, and Scam listings stay findable.
                var all = await this.LoadSearchableEntriesAsync(includeRemoved: true).ConfigureAwait(false);
                var adminIndex = DirectorySearchEngine.BuildIndex(all, await this.LoadSearchSignalsAsync().ConfigureAwait(false), alwaysShowScams: true);
                return DirectorySearchEngine.Rank(adminIndex, query);
            }

            var index = await this.GetSearchIndexAsync().ConfigureAwait(false);
            return DirectorySearchEngine.Rank(index, query);
        }

        public async Task<List<DirectorySearchEngine.RankedResult>> ExplainSearchAsync(string query)
        {
            var index = await this.GetSearchIndexAsync().ConfigureAwait(false);
            return DirectorySearchEngine.RankExplained(index, query);
        }

        /// <summary>
        /// The public search index (listings split into words + quality signals), shared by all
        /// requests. Rebuilt when a listing, review or problem report changes (checked with one
        /// cheap aggregate query per search), and at least every <see cref="SearchIndexMaxAge"/>
        /// for changes that don't touch those rows (tags, links, subcategory names).
        /// </summary>
        public async Task<DirectorySearchEngine.SearchIndex> GetSearchIndexAsync()
        {
            var fingerprint = await this.SearchFingerprintAsync().ConfigureAwait(false);
            var cached = cachedSearchIndex;
            if (cached != null && cached.Fingerprint == fingerprint && DateTime.UtcNow - cached.Index.BuiltUtc < SearchIndexMaxAge)
            {
                return cached.Index;
            }

            var entries = await this.LoadSearchableEntriesAsync(includeRemoved: false).ConfigureAwait(false);
            var signals = await this.LoadSearchSignalsAsync().ConfigureAwait(false);
            var index = DirectorySearchEngine.BuildIndex(entries, signals);
            cachedSearchIndex = new CachedSearchIndex(index, fingerprint);
            return index;
        }

        // Changes whenever a listing (status, text, KYC…), a review (approval, rating) or a
        // problem report is added or edited: count + newest change time of each table.
        private async Task<string> SearchFingerprintAsync()
        {
            var e = await this.context.DirectoryEntries.AsNoTracking()
                .GroupBy(_ => 1)
                .Select(g => new { C = g.Count(), M = g.Max(x => x.UpdateDate ?? x.CreateDate) })
                .FirstOrDefaultAsync().ConfigureAwait(false);
            var r = await this.context.DirectoryEntryReviews.AsNoTracking()
                .GroupBy(_ => 1)
                .Select(g => new { C = g.Count(), M = g.Max(x => x.UpdateDate ?? x.CreateDate) })
                .FirstOrDefaultAsync().ConfigureAwait(false);
            var p = await this.context.ProblemReports.AsNoTracking()
                .GroupBy(_ => 1)
                .Select(g => new { C = g.Count(), M = g.Max(x => x.UpdateDate ?? x.CreateDate) })
                .FirstOrDefaultAsync().ConfigureAwait(false);
            return $"{e?.C}:{e?.M.Ticks}|{r?.C}:{r?.M.Ticks}|{p?.C}:{p?.M.Ticks}";
        }

        // Review, problem-report and guarantee facts per listing, for SearchRankingModel.
        private async Task<SearchSignals> LoadSearchSignalsAsync()
        {
            var reviews = await this.context.DirectoryEntryReviews.AsNoTracking()
                .Where(r => r.ModerationStatus == ReviewModerationStatus.Approved && r.Rating.HasValue)
                .GroupBy(r => r.DirectoryEntryId)
                .Select(g => new
                {
                    Id = g.Key,
                    Count = g.Count(),
                    Sum = g.Sum(x => (double)x.Rating!.Value),
                    Last = g.Max(x => x.CreateDate),
                })
                .ToListAsync().ConfigureAwait(false);

            var openProblems = await this.context.ProblemReports.AsNoTracking()
                .Where(p => p.Status == ProblemReportStatus.Pending)
                .GroupBy(p => p.DirectoryEntryId)
                .Select(g => new { Id = g.Key, Count = g.Count() })
                .ToDictionaryAsync(x => x.Id, x => x.Count).ConfigureAwait(false);

            var guaranteed = (await this.context.DirectoryEntryGuarantees.AsNoTracking()
                .Select(x => x.DirectoryEntryId).Distinct().ToListAsync().ConfigureAwait(false)).ToHashSet();

            var byReview = reviews.ToDictionary(x => x.Id);
            var ids = byReview.Keys.Concat(openProblems.Keys).Concat(guaranteed).Distinct();
            var map = new Dictionary<int, SearchListingSignals>();
            foreach (var id in ids)
            {
                byReview.TryGetValue(id, out var rv);
                map[id] = new SearchListingSignals
                {
                    ReviewCount = rv?.Count ?? 0,
                    AverageRating = rv != null && rv.Count > 0 ? rv.Sum / rv.Count : 0,
                    LastReviewUtc = rv?.Last,
                    OpenProblemReports = openProblems.GetValueOrDefault(id),
                    HasDepositGuarantee = guaranteed.Contains(id),
                };
            }

            int totalReviews = reviews.Sum(x => x.Count);
            return new SearchSignals
            {
                ByEntryId = map,
                SiteMeanRating = totalReviews > 0 ? reviews.Sum(x => x.Sum) / totalReviews : SearchRankingModel.DefaultMeanRating,
                NowUtc = DateTime.UtcNow,
            };
        }

        // Whole directory (a few thousand rows) with the fields search needs; ranking is in memory.
        private async Task<List<DirectoryEntry>> LoadSearchableEntriesAsync(bool includeRemoved)
        {
            var entries = await this.BaseQuery()
                .Include(e => e.AdditionalSubcategories).ThenInclude(a => a.SubCategory).ThenInclude(sc => sc.Category)
                .AsNoTracking()
                .AsSplitQuery()
                .Where(e => includeRemoved || e.DirectoryStatus != DirectoryStatus.Removed)
                .ToListAsync()
                .ConfigureAwait(false);

            var links = (await this.context.AdditionalLinks
                    .AsNoTracking()
                    .Select(l => new { l.DirectoryEntryId, l.Link })
                    .ToListAsync()
                    .ConfigureAwait(false))
                .ToLookup(l => l.DirectoryEntryId, l => l.Link);

            foreach (var e in entries)
            {
                e.SearchAdditionalLinks = links[e.DirectoryEntryId].ToList();
            }

            return entries;
        }

        /// <summary>
        /// Display copies of listings shown in additional subcategories that match
        /// <paramref name="filter"/>: each copy has that subcategory's name/links/description
        /// overrides applied and its SubCategory set to the additional one. Never save them.
        /// </summary>
        private async Task<List<DirectoryEntry>> LoadAdditionalSubcategoryCopiesAsync(
            Expression<Func<DirectoryEntryAdditionalSubcategory, bool>> filter,
            bool excludeUnknown)
        {
            var rows = await this.context.DirectoryEntryAdditionalSubcategories
                .AsNoTracking()
                .Include(a => a.SubCategory).ThenInclude(sc => sc.Category)
                .Include(a => a.DirectoryEntry).ThenInclude(e => e.SubCategory!).ThenInclude(sc => sc.Category)
                .Include(a => a.DirectoryEntry).ThenInclude(e => e.EntryTags).ThenInclude(et => et.Tag)
                .Where(a => a.DirectoryEntry.DirectoryStatus != DirectoryStatus.Removed &&
                            (!excludeUnknown || a.DirectoryEntry.DirectoryStatus != DirectoryStatus.Unknown))
                .Where(filter)
                .AsSplitQuery()
                .ToListAsync()
                .ConfigureAwait(false);

            return rows.Select(a => a.ApplyTo(a.DirectoryEntry)).ToList();
        }

        /// <summary>
        /// Filter results limited to a subcategory (or category) that a listing only matched
        /// through one of its ADDITIONAL subcategories are shown with that subcategory's wording.
        /// </summary>
        private async Task<List<DirectoryEntry>> ShowAsInFilteredSubcategoryAsync(List<DirectoryEntry> items, DirectoryFilterQuery q)
        {
            int? subId = q.SubCategoryId is > 0 ? q.SubCategoryId : null;
            int? catId = q.CategoryId is > 0 ? q.CategoryId : null;
            if (subId == null && catId == null)
            {
                return items;
            }

            var needs = items
                .Where(e => subId != null ? e.SubCategoryId != subId : e.SubCategory?.CategoryId != catId)
                .Select(e => e.DirectoryEntryId)
                .ToList();
            if (needs.Count == 0)
            {
                return items;
            }

            var rows = await this.context.DirectoryEntryAdditionalSubcategories
                .AsNoTracking()
                .Include(a => a.SubCategory).ThenInclude(sc => sc.Category)
                .Where(a => needs.Contains(a.DirectoryEntryId) &&
                            (subId != null ? a.SubCategoryId == subId : a.SubCategory.CategoryId == catId))
                .ToListAsync()
                .ConfigureAwait(false);

            return items.Select(e =>
            {
                var alt = rows.Where(a => a.DirectoryEntryId == e.DirectoryEntryId)
                    .OrderBy(a => a.DirectoryEntryAdditionalSubcategoryId)
                    .FirstOrDefault();
                return needs.Contains(e.DirectoryEntryId) && alt != null ? alt.ApplyTo(e) : e;
            }).ToList();
        }

        private async Task<List<IdNameOption>> FeaturableOptionsAsync(
            System.Linq.Expressions.Expression<Func<DirectoryEntry, bool>> scope)
        {
            var rows = await this.context.DirectoryEntries
                .AsNoTracking()
                .Where(e => e.DirectoryStatus == DirectoryStatus.Admitted || e.DirectoryStatus == DirectoryStatus.Verified)
                .Where(scope)
                .OrderBy(e => e.Name)
                .Select(e => new { e.DirectoryEntryId, e.Name, e.DirectoryStatus })
                .ToListAsync()
                .ConfigureAwait(false);

            return rows
                .Select(r => new IdNameOption
                {
                    Id = r.DirectoryEntryId,
                    Name = r.DirectoryStatus == DirectoryStatus.Verified ? $"{r.Name} (Verified)" : r.Name,
                })
                .ToList();
        }

        private IQueryable<DirectoryEntry> BaseQuery()
        {
            return this.context.DirectoryEntries
                .Include(e => e.SubCategory!)
                    .ThenInclude(sc => sc.Category!)
                .Include(e => e.EntryTags)
                    .ThenInclude(et => et.Tag);
        }

        /// <summary>
        /// Filters out Removed and Unknown statuses.
        /// </summary>
        private IQueryable<DirectoryEntry> ActiveQuery()
        {
            var nonActive = new[] { DirectoryStatus.Removed, DirectoryStatus.Unknown };
            return this.BaseQuery()
                .Where(e => !nonActive.Contains(e.DirectoryStatus));
        }

        /// <summary>
        /// Groups a list of entries by their CreateDate (date-only).
        /// </summary>
        private List<GroupedDirectoryEntry> GroupByDate(List<DirectoryEntry> list)
        {
            return list
                .GroupBy(e => e.CreateDate.Date)
                .OrderByDescending(g => g.Key)
                .Select(g => new GroupedDirectoryEntry
                {
                    Date = g.Key.ToString(Common.Constants.StringConstants.DateFormat),
                    Entries = g.ToList()
                })
                .ToList();
        }

        /// <summary>
        /// Writes a snapshot of <paramref name="entry"/> to the audit log.
        /// </summary>
        private async Task WriteToAuditLogAsync(DirectoryEntry entry)
        {
            if (entry is null)
            {
                return;
            }

            await this.auditRepo.CreateAsync(new DirectoryEntriesAudit
            {
                DirectoryEntryId = entry.DirectoryEntryId,
                Name = entry.Name,
                Link = entry.Link,
                Link2 = entry.Link2,
                Link3 = entry.Link3,
                ProofLink = entry.ProofLink,
                VideoLink = entry.VideoLink,
                SourceCodeLink = entry.SourceCodeLink,
                Liquidity = entry.Liquidity,
                RateType = entry.RateType,
                SiteJavaScript = entry.SiteJavaScript,
                Cloudflare = entry.Cloudflare,
                RestrictedCountries = entry.RestrictedCountries,
                VpnPolicy = entry.VpnPolicy,
                TorPolicy = entry.TorPolicy,
                OtherRestrictions = entry.OtherRestrictions,
                CountryCode = entry.CountryCode,
                FoundedDate = entry.FoundedDate,
                Description = entry.Description,
                StreetAddress = entry.StreetAddress,
                City = entry.City,
                StateRegion = entry.StateRegion,
                PostalCode = entry.PostalCode,
                Processor = entry.Processor,
                Note = entry.Note,
                Email = entry.Email,
                Messenger = entry.Messenger,
                Social = entry.Social,
                PgpKey = entry.PgpKey,
                DirectoryStatus = entry.DirectoryStatus,
                KycPolicy = entry.KycPolicy,
                SubCategoryId = entry.SubCategoryId,
                CreateDate = entry.CreateDate,
                UpdateDate = entry.UpdateDate,
                CreatedByUserId = entry.CreatedByUserId,
                UpdatedByUserId = entry.UpdatedByUserId
            }).ConfigureAwait(false);
        }

        // Escapes the LIKE/ILIKE wildcards so user input is matched literally: without this a
        // search for "_" or "%" matches every row. Backslash is PostgreSQL's default LIKE escape.
        private static string EscapeLike(string value) =>
            value.Replace("\\", "\\\\").Replace("%", "\\%").Replace("_", "\\_");
    }
}
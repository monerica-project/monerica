using System.Text.Json;
using DirectoryManager.Data.DbContextInfo;
using DirectoryManager.Data.Enums;
using DirectoryManager.Data.Models;
using DirectoryManager.Data.Repositories.Implementations;
using Microsoft.EntityFrameworkCore;

namespace DirectoryManager.GuaranteeSync
{
    public sealed record SyncResult(IReadOnlyList<SyncChange> Changes, IReadOnlyList<string> Unmatched, IReadOnlyList<string> NotInFeed, string? Problem);
}

using System.Text.Json;
using DirectoryManager.Data.DbContextInfo;
using DirectoryManager.Data.Enums;
using DirectoryManager.Data.Models;
using DirectoryManager.Data.Repositories.Implementations;
using Microsoft.EntityFrameworkCore;

namespace DirectoryManager.GuaranteeSync
{
    /// <summary>One service in OrangeFren's guarantee feed.</summary>
    public sealed record FeedService(string Name, decimal Btc);
}

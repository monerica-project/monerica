using DirectoryManager.Data.Models;
using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Caching.Memory;

namespace DirectoryManager.Web.Services.Implementations
{
    /// <summary>The result of one login attempt.</summary>
    public sealed record AdminLoginResult(AdminLoginOutcome Outcome, ApplicationUser? User, bool UsedSecondFactor)
    {
        public static AdminLoginResult Failed { get; } = new(AdminLoginOutcome.Failed, null, false);
    }
}

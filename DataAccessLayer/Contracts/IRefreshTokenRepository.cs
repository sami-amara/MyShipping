using System;
using System.Threading.Tasks;

namespace DataAccessLayer.Contracts
{
    public interface IRefreshTokenRepository
    {
        /// <summary>
        /// Revokes the token only if it is still active, in a single database command.
        /// Returns true when THIS call did the revoking, false when someone else got there first.
        /// </summary>
        Task<bool> TryRevokeActiveAsync(Guid tokenId, string reason);
    }
}
using DataAccessLayer.Contracts;
using DataAccessLayer.DbContext;
using Microsoft.EntityFrameworkCore;
using System;
using System.Threading.Tasks;

namespace DataAccessLayer.Repositories
{
    public class RefreshTokenRepository : IRefreshTokenRepository
    {
        // Same values RefreshTokenService uses: 1 = active, 2 = revoked
        private const int ActiveState = 1;
        private const int RevokedState = 2;

        private readonly ShippingContext _context;

        public RefreshTokenRepository(ShippingContext context)
        {
            _context = context;
        }

        public async Task<bool> TryRevokeActiveAsync(Guid tokenId, string reason)
        {
            var now = DateTime.UtcNow;

            // One UPDATE ... WHERE Id = @id AND CurrentState = 1 statement.
            // SQL Server runs it atomically, so only one caller can change the row.
            var rowsChanged = await _context.TbRefreshTokens
                .Where(t => t.Id == tokenId && t.CurrentState == ActiveState)
                .ExecuteUpdateAsync(s => s
                    .SetProperty(t => t.CurrentState, RevokedState)
                    .SetProperty(t => t.RevokedReason, reason)
                    .SetProperty(t => t.RevokedAt, (DateTime?)now)
                    .SetProperty(t => t.UpdatedDate, (DateTime?)now));

            return rowsChanged == 1;
        }
    }
}
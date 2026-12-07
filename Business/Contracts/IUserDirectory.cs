using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;



    namespace Business.Contracts
    {
        /// <summary>
        /// Read-only questions about users that other services ask (for example "what is the display
        /// name of the user who created this shipment?"). It does not log anyone in or change anything.
        /// More lookups (by id, by email, all users) will move here when IUserService is retired.
        /// </summary>
        public interface IUserDirectory
        {
            /// <summary>Maps user ids to display names ("First Last", or the user name when there is no name).</summary>
            Task<Dictionary<Guid, string>> GetUserDisplayNamesAsync(IEnumerable<Guid?> userIds);
        }
    }


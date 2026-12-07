using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace Business.Contracts
{
   
        /// <summary>Answers one question: which user is making this request?</summary>
        public interface ICurrentUser
        {
       
            Guid GetLoggedInUser();
            Task<Guid> GetLoggedInUserAsync();

            /// <summary>True when the signed-in user has the role. False when nobody is signed in (fails closed).</summary>
            bool IsInRole(string role);

        }
    
}

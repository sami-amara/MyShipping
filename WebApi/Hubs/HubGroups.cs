namespace WebApi.Hubs
{
    /// <summary>
    /// SignalR group names. A group is a named list of connections: we can send a message
    /// to "everyone in group X" instead of to every connected browser (Clients.All).
    /// </summary>
    public static class HubGroups
    {
        /// <summary>Every connected staff member (Admin, Reviewer, Operation, OperationManager).</summary>
        public const string Staff = "staff";

        /// <summary>One group per user, so a customer only hears about their own shipments.</summary>
        public static string ForUser(string userId) => "user:" + userId.ToLowerInvariant();
        public static string ForUser(Guid userId) => ForUser(userId.ToString());
    }
}
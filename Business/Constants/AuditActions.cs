namespace Business.Constants
{
    /// <summary>
    /// The Action values stored in the AccountAuditLogs table.
    /// NEVER change an existing value: old database rows were written with it.
    /// (Not the same list as SecurityEventTypes, which names the events in the log files.)
    /// </summary>
    public static class AuditActions
    {
        public const string SuccessfulLogin = "SuccessfulLogin";
        public const string FailedLoginInvalidPassword = "FailedLoginAttempt_InvalidPassword";
        public const string FailedLoginLockedOut = "FailedLoginAttempt_LockedOut";
        public const string FailedLoginDeactivated = "FailedLoginAttempt_Deactivated";
        public const string Deactivated = "Deactivated";
        public const string Reactivated = "Reactivated";
        public const string ReactivationCodeSent = "ReactivationCodeSent";
        public const string FailedReactivationCode = "FailedReactivationCode";
        public const string PasswordChanged = "PasswordChanged";
        public const string PasswordChangeFailed = "PasswordChangeFailed";
        public const string PasswordReset = "PasswordReset";
        public const string LockedByAdmin = "LockedByAdmin";
        public const string UnlockedByAdmin = "UnlockedByAdmin";
        public const string Registered = "Registered";
        public const string CreatedByAdmin = "CreatedByAdmin";
        public const string RoleChanged = "RoleChanged";

        /// <summary>Every action, in the order the AuditLogs filter dropdown shows them.</summary>
        public static readonly string[] All =
        {
            SuccessfulLogin, FailedLoginInvalidPassword, FailedLoginLockedOut, FailedLoginDeactivated,
            Deactivated, Reactivated, ReactivationCodeSent, FailedReactivationCode,
            PasswordChanged, PasswordChangeFailed, PasswordReset, LockedByAdmin, UnlockedByAdmin,
            Registered, CreatedByAdmin, RoleChanged
        };
    }
}


















//namespace Business.Constants
//{
//    /// <summary>
//    /// The Action values stored in the AccountAuditLogs table.
//    /// NEVER change an existing value: old database rows were written with it.
//    /// (Not the same list as SecurityEventTypes, which names the events in the log files.)
//    /// </summary>
//    public static class AuditActions
//    {
//        public const string SuccessfulLogin = "SuccessfulLogin";
//        public const string FailedLoginInvalidPassword = "FailedLoginAttempt_InvalidPassword";
//        public const string FailedLoginLockedOut = "FailedLoginAttempt_LockedOut";
//        public const string FailedLoginDeactivated = "FailedLoginAttempt_Deactivated";
//        public const string Deactivated = "Deactivated";
//        public const string Reactivated = "Reactivated";
//        public const string ReactivationCodeSent = "ReactivationCodeSent";
//        public const string FailedReactivationCode = "FailedReactivationCode";
//        public const string PasswordChanged = "PasswordChanged";
//        public const string PasswordChangeFailed = "PasswordChangeFailed";
//        public const string PasswordReset = "PasswordReset";
//        public const string LockedByAdmin = "LockedByAdmin";
//        public const string UnlockedByAdmin = "UnlockedByAdmin";
//        public const string CreatedByAdmin = "CreatedByAdmin";
//        public const string RoleChanged = "RoleChanged";

//        /// <summary>Every action, in the order the AuditLogs filter dropdown shows them.</summary>
//        public static readonly string[] All =
//        {
//            SuccessfulLogin, FailedLoginInvalidPassword, FailedLoginLockedOut, FailedLoginDeactivated,
//            Deactivated, Reactivated, ReactivationCodeSent, FailedReactivationCode,
//            PasswordChanged, PasswordChangeFailed, PasswordReset, LockedByAdmin, UnlockedByAdmin,
//            CreatedByAdmin, RoleChanged
//        };
//    }
//}


















////using System;
////using System.Collections.Generic;
////using System.Linq;
////using System.Text;
////using System.Threading.Tasks;

////namespace Business.Constants
////{
////    public static class AuditActions
////    {
////        public const string SuccessfulLogin = "SuccessfulLogin";
////        public const string FailedLoginInvalidPassword = "FailedLoginAttempt_InvalidPassword";
////        public const string FailedLoginLockedOut = "FailedLoginAttempt_LockedOut";
////        public const string FailedLoginDeactivated = "FailedLoginAttempt_Deactivated";
////        public const string Deactivated = "Deactivated";
////        public const string Reactivated = "Reactivated";
////        public const string ReactivationCodeSent = "ReactivationCodeSent";
////        public const string FailedReactivationCode = "FailedReactivationCode";
////        public const string PasswordChanged = "PasswordChanged";
////        public const string PasswordReset = "PasswordReset";
////        public const string LockedByAdmin = "LockedByAdmin";
////        public const string UnlockedByAdmin = "UnlockedByAdmin";
////        public const string CreatedByAdmin = "CreatedByAdmin";
////        public const string RoleChanged = "RoleChanged";

////        /// <summary>Every action, in the order the AuditLogs filter dropdown shows them.</summary>
////        public static readonly string[] All =
////        {
////            SuccessfulLogin, FailedLoginInvalidPassword, FailedLoginLockedOut, FailedLoginDeactivated,
////            Deactivated, Reactivated, ReactivationCodeSent, FailedReactivationCode,
////            PasswordChanged, PasswordReset, LockedByAdmin, UnlockedByAdmin,
////            CreatedByAdmin, RoleChanged
////        };
////    }
////}

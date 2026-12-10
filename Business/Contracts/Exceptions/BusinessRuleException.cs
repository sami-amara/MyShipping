using System;

namespace Business.Contracts.Exceptions
{
    /// <summary>
    /// A business rule said no (e.g. "Shipment must be paid before it can be shipped").
    /// CONTRACT: the message is written for the end user and is safe to show.
    /// Never put provider errors, SQL, paths or ids you would not want a stranger to read in it.
    /// Derives from InvalidOperationException so existing catch blocks keep working during the migration.
    /// </summary>
    public class BusinessRuleException : InvalidOperationException
    {
        public BusinessRuleException(string message) : base(message) { }
    }
}
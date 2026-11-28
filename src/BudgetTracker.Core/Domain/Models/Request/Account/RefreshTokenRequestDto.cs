using System;
using System.Collections.Generic;
using System.Linq;
using System.Text;
using System.Threading.Tasks;

namespace BudgetTracker.Core.Domain.Models.Request.Account
{
    public class RefreshTokenRequestDto
    {
        public long AccountId { get; set; }

        // Ausente em tokens emitidos antes das sessões por aparelho.
        public long? SessionId { get; set; }
        public required string RefreshToken { get; set; }
    }
}



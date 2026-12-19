using System.Collections.Generic;
using Dorbit.Framework.Contracts.Entities;
using Dorbit.Framework.Utils.Json;

namespace Dorbit.Framework.Entities.Abstractions;

public interface IAuditLog
{
    [JsonField]
    public List<AuditLog> Audits { get; set; }
}
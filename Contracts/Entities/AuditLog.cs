using System;
using System.ComponentModel.DataAnnotations.Schema;

namespace Dorbit.Framework.Contracts.Entities;

[NotMapped]
public class AuditLog
{
    public Guid? UserId { get; set; }
    public LogAction Action { get; set; }
    public DateTime Time { get; set; }
}
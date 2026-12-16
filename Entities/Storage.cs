using System;
using System.ComponentModel.DataAnnotations;
using Dorbit.Framework.Entities.Abstractions;
using Microsoft.EntityFrameworkCore;

namespace Dorbit.Framework.Entities;

[Index(nameof(UserId))]
public class Storage : FullEntity
{
    public Guid UserId { get; set; }
    [MaxLength(32)]
    public string Name { get; set; }
    public long Capacity { get; set; }
    public long MaxFileSize { get; set; }
    public long MaxFileCount { get; set; }
}
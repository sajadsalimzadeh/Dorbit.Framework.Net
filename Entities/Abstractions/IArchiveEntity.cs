using System;

namespace Dorbit.Framework.Entities.Abstractions;

public interface IArchiveEntity : IEntity
{
    DateTime? ArchiveTime { get; set; }
}
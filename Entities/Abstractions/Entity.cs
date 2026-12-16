using System;

namespace Dorbit.Framework.Entities.Abstractions;

public abstract class Entity<TKey> : IEntity<TKey>
{
    public virtual TKey Id { get; set; }
}

public abstract class Entity : Entity<Guid>, IEntity;
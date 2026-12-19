using System;
using System.Text.Json;

namespace Dorbit.Framework.Contracts.Databases;

public class DatabaseUpdateOptionsWithMask<TEntity>(Type mask) : DatabaseUpdateOptions<TEntity>
{
    public Type Mask { get; } = mask;
}
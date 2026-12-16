using System;
using Microsoft.EntityFrameworkCore.Query;

namespace Dorbit.Framework.Contracts.Databases;

public class DatabaseUpdateOptionsWithActionBuilder<TEntity>(Action<UpdateSettersBuilder<TEntity>> action) : DatabaseUpdateOptions<TEntity>
{
    public Action<UpdateSettersBuilder<TEntity>> Action { get; } = action;
}
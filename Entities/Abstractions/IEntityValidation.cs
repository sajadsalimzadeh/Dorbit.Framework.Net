using Dorbit.Framework.Exceptions;

namespace Dorbit.Framework.Entities.Abstractions;

public interface IEntityValidation
{
    void Validate(ModelValidationException e);
}
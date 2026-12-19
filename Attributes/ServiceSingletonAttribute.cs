using Microsoft.Extensions.DependencyInjection;

namespace Dorbit.Framework.Attributes;

public class ServiceSingletonAttribute : ServiceRegisterAttribute
{
    public ServiceSingletonAttribute()
    {
        Lifetime = ServiceLifetime.Singleton;
    }
}
using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.CompilerServices;
using System.Linq;
using System.Reflection;
using Dorbit.Framework.Attributes;
using Dorbit.Framework.Utils;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;

namespace Dorbit.Framework.Extensions;

public static class ServiceCollectionExtensions
{
    private static readonly ConditionalWeakTable<IServiceCollection, IMvcBuilder> MvcBuilders = new();

    private class Descriptor
    {
        public int Order { get; set; }
        public ServiceDescriptor ServiceDescriptor { get; set; }
    }

    public static void RegisterServicesByAssembly(this IServiceCollection services, Assembly entryAssembly, string[] prefixes)
    {
        var allAssemblies = AppDomain.CurrentDomain.GetAssemblies(prefixes);
        var descriptors = new List<Descriptor>();
        var interfaceCache = new Dictionary<Type, Type[]>();
        foreach (var assembly in allAssemblies)
        {
            services.AddControllers(assembly);
            foreach (var serviceType in GetLoadableTypes(assembly))
            {
                var registerAttr = serviceType.GetCustomAttribute<ServiceRegisterAttribute>();
                if (registerAttr is null) continue;
                services.RegisterServicesByAttribute(serviceType, serviceType, registerAttr, descriptors,
                    registerAttr.RecursiveLevelCount, interfaceCache);
            }
        }

        foreach (var descriptor in descriptors.OrderBy(x => x.Order))
        {
            services.Add(descriptor.ServiceDescriptor);
        }
    }

    private static IEnumerable<Type> GetLoadableTypes(Assembly assembly)
    {
        try
        {
            return assembly.GetTypes();
        }
        catch (ReflectionTypeLoadException exception)
        {
            return exception.Types.OfType<Type>();
        }
    }

    private static Type[] GetInterfacesDirect(Type type, Dictionary<Type, Type[]> cache)
    {
        if (cache.TryGetValue(type, out var cached))
            return cached;

        var interfaces = type.GetInterfaces();
        if (interfaces.Length <= 1)
            return cache[type] = interfaces;

        var inherited = new HashSet<Type>();
        foreach (var item in interfaces)
            inherited.UnionWith(item.GetInterfaces());

        return cache[type] = interfaces.Where(item => !inherited.Contains(item)).ToArray();
    }

    private static void RegisterServicesByAttribute(this IServiceCollection services,
        Type serviceType, Type implementationType,
        ServiceRegisterAttribute registerAttr,
        List<Descriptor> descriptors, int level, Dictionary<Type, Type[]> interfaceCache)
    {
        if (serviceType.IsInterface)
        {
            descriptors.Add(new Descriptor()
            {
                Order = registerAttr.Order,
                ServiceDescriptor = new ServiceDescriptor(serviceType, sp => sp.GetService(implementationType), registerAttr.Lifetime)
            });
        }
        else if (!implementationType.IsAbstract)
        {
            descriptors.Add(new Descriptor()
            {
                Order = registerAttr.Order,
                ServiceDescriptor = new ServiceDescriptor(serviceType, implementationType, registerAttr.Lifetime)
            });
        }

        if (registerAttr.Recursive && level >= 0)
        {
            foreach (var type in GetInterfacesDirect(serviceType, interfaceCache))
            {
                services.RegisterServicesByAttribute(type, implementationType, registerAttr, descriptors, level - 1, interfaceCache);
            }
        }
    }

    public static T BindConfiguration<T>(this IServiceCollection services, params string[] additionalEnvironments) where T : class
    {
        var environment = EnvironmentUtil.GetEnvironment();
        Console.WriteLine($"Bind Configuration '{typeof(T).Name}' With Environment: {environment} {Path.Combine(AppDomain.CurrentDomain.BaseDirectory)}");
        var configurationBuilder = new ConfigurationBuilder();
        configurationBuilder.BuildDorbit();

        foreach (var additionalEnvironment in additionalEnvironments)
        {
            configurationBuilder.AddJsonFile($"appsettings.{additionalEnvironment}.json", true, true);
        }

        var settings = configurationBuilder.Build();
        var appSettings = Activator.CreateInstance<T>();
        settings.Bind(appSettings);
        services.Configure<T>(settings);
        services.AddSingleton(appSettings);
        return appSettings;
    }

    public static IMvcBuilder AddControllers(this IServiceCollection services, Assembly assembly)
    {
        var mvcBuilder = MvcBuilders.GetValue(services, collection =>
        {
            var builder = collection.AddControllers();
            collection.TryAddSingleton(builder);
            return builder;
        });

        mvcBuilder.AddApplicationPart(assembly);
        return mvcBuilder;
    }

    public static IMvcBuilder AddControllers<T>(this IServiceCollection services)
    {
        return services.AddControllers(typeof(T).Assembly);
    }
}
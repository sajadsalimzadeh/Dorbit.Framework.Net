using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Security.Principal;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using AutoMapper;
using Dorbit.Framework.Configs;
using Dorbit.Framework.Configs.Abstractions;
using Dorbit.Framework.Contracts.Databases;
using Dorbit.Framework.Contracts.Settings;
using Dorbit.Framework.Converters;
using Dorbit.Framework.Database;
using Dorbit.Framework.Entities;
using Dorbit.Framework.Extensions;
using Dorbit.Framework.Middlewares;
using Dorbit.Framework.Repositories;
using Dorbit.Framework.Services;
using Dorbit.Framework.Services.Abstractions;
using LettuceEncrypt;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.HttpOverrides;
using Microsoft.AspNetCore.Mvc;
using Microsoft.AspNetCore.ResponseCompression;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Caching.Memory;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Microsoft.Extensions.Hosting;
using Microsoft.OpenApi;
using OpenTelemetry.Metrics;
using Serilog;
using Swashbuckle.AspNetCore.SwaggerGen;
using Swashbuckle.AspNetCore.SwaggerUI;
using IStartup = Dorbit.Framework.Services.Abstractions.IStartup;
using LettuceEncryptKestrelHttpsOptionsExtensions = Microsoft.AspNetCore.Hosting.LettuceEncryptKestrelHttpsOptionsExtensions;
using ListenOptionsHttpsExtensions = Microsoft.AspNetCore.Hosting.ListenOptionsHttpsExtensions;
using WebHostBuilderKestrelExtensions = Microsoft.AspNetCore.Hosting.WebHostBuilderKestrelExtensions;

namespace Dorbit.Framework;

public static class Framework
{
    public static bool InMemory { get; private set; }
    public static Thread MainThread { get; private set; }
    public static IHostApplicationLifetime HostApplicationLifetime { get; private set; }
    public static IServiceProvider ServiceProvider { get; private set; }
    public static IModule Current { get; internal set; }
    public static IMemoryCache MemoryCache { get; private set; }
    public static IMapper Mapper { get; private set; }

    public static CancellationToken StoppingToken => HostApplicationLifetime.ApplicationStopping;

    private static List<ConfigSwaggerDoc> _swaggerConfigs;

    public static IServiceCollection AddDorbitFramework<T>(this IServiceCollection services, Configs configs)
    {
        MainThread = Thread.CurrentThread;

        configs.SwaggerConfigs.Insert(0, new ConfigSwaggerDoc("all", "All"));
        configs.SwaggerConfigs.Add(new ConfigSwaggerDoc("framework", "Framework"));

        if (!configs.Namespaces.Contains("Dorbit"))
        {
            configs.Namespaces.Add("Dorbit");
        }

        var wwwrootPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "wwwroot");
        if (!Directory.Exists(wwwrootPath)) Directory.CreateDirectory(wwwrootPath);


        Directory.SetCurrentDirectory(AppDomain.CurrentDomain.BaseDirectory);

        AppContext.SetSwitch("Npgsql.EnableLegacyTimestampBehavior", true);
        AppContext.SetSwitch("Npgsql.DisableDateTimeInfinityConversions", true);

        var appSettingPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "appsettings.custom.json");

        if (!File.Exists(appSettingPath))
        {
            File.WriteAllText(appSettingPath, "{}");
        }

        services.TryAddSingleton(services);
        services.AddResponseCaching();
        services.AddMemoryCache();
        services.AddHttpContextAccessor();
        services.AddDistributedMemoryCache();
        services.AddSerilog();
        services.AddRazorPages();

        services.AddSwaggerGen(options =>
        {
            options.EnableAnnotations();
            options.CustomSchemaIds(type => type.FullName);
            options.ResolveConflictingActions(apiDescriptions => apiDescriptions.First());

            _swaggerConfigs = configs.SwaggerConfigs;
            foreach (var swagger in configs.SwaggerConfigs)
            {
                options.SwaggerDoc(swagger.Name, new OpenApiInfo()
                {
                    Title = swagger.Title,
                    Version = swagger.Name
                });
            }

            // Use ApiExplorer to group by version
            options.DocInclusionPredicate((docName, apiDesc) =>
            {
                if (docName == "all") return true;
                if (!apiDesc.TryGetMethodInfo(out var methodInfo)) return false;
                if (methodInfo.ReflectedType?.Namespace is null) return false;

                var swaggerConfigs = configs.SwaggerConfigs.Where(x => x.Name == docName).ToList();

                if (swaggerConfigs.Any(x =>
                        x.PrefixNamespace != null && methodInfo.ReflectedType.Namespace.StartsWith(x.PrefixNamespace)))
                {
                    return true;
                }

                var apiExplorerVersions = methodInfo.ReflectedType
                    .GetCustomAttributes(true)
                    .OfType<ApiExplorerSettingsAttribute>()
                    .Select(attr => attr.GroupName);

                if (swaggerConfigs.Any(x => apiExplorerVersions.Contains(x.Name)))
                {
                    return true;
                }

                return false;
            });
        });

        services.AddResponseCompression(options =>
        {
            options.EnableForHttps = true;
            options.Providers.Add<BrotliCompressionProvider>();
            options.Providers.Add<GzipCompressionProvider>();
        });

        services.Configure<BrotliCompressionProviderOptions>(options => { options.Level = CompressionLevel.Fastest; });
        services.Configure<GzipCompressionProviderOptions>(options => { options.Level = CompressionLevel.Fastest; });
        services.Configure<ForwardedHeadersOptions>(options => { options.ForwardedHeaders = ForwardedHeaders.XForwardedFor | ForwardedHeaders.XForwardedProto; });

        services.AddCors(options =>
        {
            options.AddDefaultPolicy(policyBuilder =>
            {
                configs.AllowedOrigins ??=
                [
                    "^http://localhost:\\d+",
                    "^http?://127\\.0\\.0\\.1:\\d+"
                ];
                var patterns = configs.AllowedOrigins.Where(x => !string.IsNullOrWhiteSpace(x))
                    .Select(x => new Regex(x, RegexOptions.CultureInvariant | RegexOptions.IgnoreCase,
                        TimeSpan.FromMilliseconds(250)))
                    .ToList();
                policyBuilder
                    .SetIsOriginAllowed(origin => IsAllowedOrigin(origin, patterns))
                    .AllowAnyHeader()
                    .AllowAnyMethod()
                    .AllowCredentials();
            });
        });
        services.RegisterServicesByAssembly(typeof(T).Assembly, configs.Namespaces.ToArray());

        services.AddScoped<IPrincipal>(sp => sp.GetService<IHttpContextAccessor>()?.HttpContext?.User);

        services.AddAutoMapper(cfg =>
        {
            cfg.AddMaps(typeof(Framework).Assembly);
            if (!string.IsNullOrWhiteSpace(configs.AutoMapperLicenseKey))
                cfg.LicenseKey = configs.AutoMapperLicenseKey;
        });

        services.AddSignalR();

        services.AddControllersWithViews()
            .AddJsonOptions(options =>
            {
                options.JsonSerializerOptions.ReferenceHandler = ReferenceHandler.IgnoreCycles;
                options.JsonSerializerOptions.Converters.Add(new UtcDateTimeConverter());
                options.JsonSerializerOptions.WriteIndented = false;
                options.JsonSerializerOptions.DictionaryKeyPolicy = JsonNamingPolicy.CamelCase;
                options.JsonSerializerOptions.DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull;
            });

        var endppoint = configs.ConfigOpenTelemetry.Configuration["Endpoint"];
        if (endppoint is not null)
        {
            services.AddOpenTelemetry()
                .WithMetrics(metrics =>
                {
                    metrics.AddMeter(
                        "Microsoft.AspNetCore.Hosting",
                        "Microsoft.AspNetCore.Routing",
                        "Microsoft.AspNetCore.Server.Kestrel",
                        "Microsoft.AspNetCore.Diagnostics",
                        "Microsoft.AspNetCore.RateLimiting",
                        "System.Runtime",
                        "System.Net.Http",
                        "System.Net.NameResolution",
                        "Microsoft.EntityFrameworkCore",
                        "Microsoft.AspNetCore.Authentication",
                        "Microsoft.AspNetCore.Authorization"
                    );

                    metrics.AddOtlpExporter((exporterOptions, readerOptions) =>
                    {
                        exporterOptions.Endpoint = new Uri(endppoint);

                        var intervalInSeconds = configs.ConfigOpenTelemetry.Configuration["IntervalInSeconds"];
                        if (intervalInSeconds is not null && int.TryParse(intervalInSeconds, out var intervalInSecondsInt))
                            readerOptions.PeriodicExportingMetricReaderOptions.ExportIntervalMilliseconds = intervalInSecondsInt * 1000;
                    });
                });
        }

        var frameworkDbContextConfiguration = configs.DbContextConfiguration ?? (builder => builder.UseInMemoryDatabase("Framework"));
        services.AddDbContextPool<FrameworkDbContext>(frameworkDbContextConfiguration);

        configs.ConfigProject?.Configure(services);
        configs.ConfigFile?.Configure(services);
        configs.ConfigMessageProviders?.Configure(services);
        configs.ConfigCaptcha?.Configure(services);
        configs.ConfigGeo?.Configure(services);
        configs.ConfigOpenAi?.Configure(services);
        configs.ConfigWebPush.Configure(services);
        configs.ConfigJira.Configure(services);
        configs.ConfigIpFilter.Configure(services);
        configs.ConfigIdentity.Configure(services);
        configs.ConfigTranslation.Configure(services);
        configs.ConfigOpenWeather.Configure(services);
        configs.ConfigOpenTelemetry.Configure(services);

        return services;
    }

    public class Configs(IConfiguration configuration)
    {
        public string AutoMapperLicenseKey { get; init; } = configuration["AutoMapper:LicenseKey"];
        public List<string> Namespaces { get; init; } = configuration.GetSection("Namespaces").Get<List<string>>();

        public List<string> AllowedOrigins { get; set; } =
            configuration.GetSection("AllowedOrigins").Get<List<string>>() ?? configuration.GetSection("AllowedHosts").Get<List<string>>();

        public IConfig<ConfigProject> ConfigProject { get; init; } = configuration.GetConfig<ConfigProject>("Project");
        public IConfig<ConfigFile> ConfigFile { get; init; } = configuration.GetConfig<ConfigFile>("File");

        public IConfig<ConfigMessageProviders> ConfigMessageProviders { get; init; } =
            configuration.GetConfig<ConfigMessageProviders>("MessageProviders");

        public IConfig<ConfigCaptcha> ConfigCaptcha { get; init; } = configuration.GetConfig<ConfigCaptcha>("Captcha");
        public IConfig<ConfigGeo> ConfigGeo { get; init; } = configuration.GetConfig<ConfigGeo>("Geo");
        public IConfig<ConfigOpenAi> ConfigOpenAi { get; set; } = configuration.GetConfig<ConfigOpenAi>("OpenAi");
        public IConfig<ConfigWebPush> ConfigWebPush { get; set; } = configuration.GetConfig<ConfigWebPush>("WebPush");
        public IConfig<ConfigJira> ConfigJira { get; set; } = configuration.GetConfig<ConfigJira>("Jira");
        public IConfig<ConfigIpFilter> ConfigIpFilter { get; set; } = configuration.GetConfig<ConfigIpFilter>("IpFilter");
        public IConfig<ConfigIdentity> ConfigIdentity { get; init; } = configuration.GetConfig<ConfigIdentity>("Identity");
        public IConfig<ConfigTranslation> ConfigTranslation { get; init; } = configuration.GetConfig<ConfigTranslation>("Translation");
        public IConfig<ConfigOpenWeather> ConfigOpenWeather { get; init; } = configuration.GetConfig<ConfigOpenWeather>("OpenWeather");
        public IConfig<ConfigOpenTelemetry> ConfigOpenTelemetry { get; set; } = configuration.GetConfig<ConfigOpenTelemetry>("OpenTelemetry");

        public List<ConfigSwaggerDoc> SwaggerConfigs { get; set; } = new();

        public Action<DbContextOptionsBuilder> DbContextConfiguration { get; init; }
    }

    private static bool IsAllowedOrigin(string origin, List<Regex> patterns)
    {
        if (string.IsNullOrEmpty(origin) || !Uri.TryCreate(origin, UriKind.Absolute, out var uri))
            return false;
        if (uri.Scheme != Uri.UriSchemeHttp && uri.Scheme != Uri.UriSchemeHttps)
            return false;

        var authority = uri.GetLeftPart(UriPartial.Authority);
        foreach (var pattern in patterns)
        {
            Match match;
            try
            {
                match = pattern.Match(authority);
            }
            catch (RegexMatchTimeoutException)
            {
                continue;
            }

            if (!match.Success) continue;
            if (match.Index == 0 && match.Length == authority.Length) return true;

            var matchedHost = match.Value.TrimStart('/');
            if (matchedHost.Equals(uri.Host, StringComparison.OrdinalIgnoreCase)) return true;
            if (match.Value.Equals("//" + uri.Host, StringComparison.OrdinalIgnoreCase)) return true;
            if (matchedHost.Equals(uri.Authority, StringComparison.OrdinalIgnoreCase)) return true;
        }

        return false;
    }

    public static WebApplication UseDorbitFramework(this WebApplication app)
    {
        ServiceProvider = app.Services;
        HostApplicationLifetime = ServiceProvider.GetService<IHostApplicationLifetime>();
        Current = ServiceProvider.GetRequiredService<IModule>();
        MemoryCache = ServiceProvider.GetRequiredService<IMemoryCache>();
        Mapper = ServiceProvider.GetRequiredService<IMapper>();

        var defaultFilesOptions = new DefaultFilesOptions();
        defaultFilesOptions.DefaultFileNames.Add("index.html");
        app.UseDefaultFiles(defaultFilesOptions);
        app.UseStaticFiles();
        app.UseCors();
        app.UseRouting();
        app.UseSwagger(o => { o.OpenApiVersion = OpenApiSpecVersion.OpenApi2_0; });
        app.UseSwaggerUI(o =>
        {
            o.EnableFilter();
            o.DocExpansion(DocExpansion.None);

            if (_swaggerConfigs is not null)
            {
                foreach (var group in _swaggerConfigs)
                {
                    o.SwaggerEndpoint($"/swagger/{group.Name}/swagger.json", group.Title);
                }
            }
        });

        app.UseExceptionHandler("/Error");
        app.UseForwardedHeaders();
        app.UseHsts();

        app.UseMiddleware<ExceptionMiddleware>();
        app.UseMiddleware<CancellationTokenMiddleware>();
        app.UseResponseCaching();
        app.UseResponseCompression();


        return app;
    }

    public static async Task PrepareDorbitFrameworkAsync(this WebApplication app, string[] args)
    {
        InMemory = args.Contains("inmemory");

        await app.MigrateAllAsync();

        using (var scope = app.Services.CreateScope())
        {
            var serviceProvider = scope.ServiceProvider;
            var modules = serviceProvider.GetServices<IModule>();
            var logger = serviceProvider.GetService<ILogger>();
            var settingService = serviceProvider.GetService<SettingService>();
            var settingRepository = serviceProvider.GetService<SettingRepository>();

            foreach (var module in modules)
            {
                var settingDefinitions = await module.GetAllSettingDefinitionAsync();
                var settings = settingRepository.Set().Where(x => x.ModuleId == module.Id);
                foreach (var settingDefinition in settingDefinitions)
                {
                    var setting = settings.FirstOrDefault(x => x.Key == settingDefinition.Key) ?? await settingRepository.InsertAsync(new Setting()
                    {
                        Key = settingDefinition.Key,
                        ModuleId = module.Id,
                        Type = settingDefinition.Type.AssemblyQualifiedName,
                        Access = settingDefinition.Access,
                        IsEncrypted = settingDefinition.IsEncrypted,
                    }.SetValue(settingDefinition.DefaultValue));

                    var isUpdate = false;
                    if (setting.Access != settingDefinition.Access) isUpdate = true;
                    else if (Type.GetType(setting.Type) != settingDefinition.Type) isUpdate = true;
                    else if (setting.IsEncrypted != settingDefinition.IsEncrypted) isUpdate = true;

                    if (setting.Value is null)
                    {
                        isUpdate = true;
                        setting.SetValue(settingDefinition.DefaultValue);
                    }

                    try
                    {
                        if (settingDefinition.Type is null) throw new Exception("Type can not be null");
                        if (setting.Value is not null) JsonSerializer.Deserialize(setting.Value, settingDefinition.Type);
                    }
                    catch (Exception e)
                    {
                        isUpdate = true;
                        setting.SetValue(settingDefinition.DefaultValue);
                        logger.Error(e, "Value is not valid\n\n" + e.Message);
                    }

                    if (isUpdate)
                    {
                        setting.Type = settingDefinition.Type?.AssemblyQualifiedName;
                        setting.Access = settingDefinition.Access;
                        setting.IsEncrypted = settingDefinition.IsEncrypted;
                        await settingRepository.UpdateAsync(setting, new DatabaseUpdateOptionsWithPropertyNames<Setting>(
                            nameof(Setting.Type),
                            nameof(Setting.Access),
                            nameof(Setting.IsEncrypted),
                            nameof(Setting.Value)
                        ));
                    }
                }
            }

            await settingService.InitAsync(StoppingToken);
        }

        var startups = app.Services.GetServices<IStartup>();
        await Task.WhenAll(startups.Select(startup => startup.RunAsync()).ToArray());

        if (args.Contains("cli"))
        {
            await app.RunCliAsync();
        }
    }

    public static WebApplicationBuilder UseDorbitSerilog(this WebApplicationBuilder builder,
        Action<LoggerConfiguration> configure = null)
    {
        var loggerConfiguration = new LoggerConfiguration()
            .ReadFrom.Configuration(builder.Configuration)
            .Enrich.WithProperty("AppVersion", builder.Configuration.GetValue<string>("Version") ?? "1.0.0");

        configure?.Invoke(loggerConfiguration);

        var logger = loggerConfiguration.CreateLogger();
        builder.Host.UseSerilog(logger);

        return builder;
    }

    public class ConfigSwaggerDoc(string name, string title, string prefixNamespace = null)
    {
        public string Name { get; } = name;
        public string Title { get; } = title;
        public string PrefixNamespace { get; set; } = prefixNamespace;
    }

    public static void UseDorbitLetsEncrypt(this WebApplicationBuilder builder)
    {
        if (builder.Environment.IsProduction())
        {
            var path = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "../Certificates/");
            if (!Directory.Exists(path)) Directory.CreateDirectory(path);
            builder.Services.AddLettuceEncrypt(options => { options.RenewDaysInAdvance = TimeSpan.FromDays(5); })
                .PersistDataToDirectory(new DirectoryInfo(path), "123456");

            builder.WebHost.UseKestrel(options =>
            {
                var appServices = options.ApplicationServices;
                options.ListenAnyIP(80);
                options.ListenAnyIP(443, o => o.UseHttps(h => { h.UseLettuceEncrypt(appServices); }));
            });
        }
    }


    public static WebApplicationBuilder UseDorbitFrameworKestrel(this WebApplicationBuilder builder)
    {
        builder.WebHost.UseKestrel(config => { config.AddServerHeader = false; });
        return builder;
    }

    public static ConfigureWebHostBuilder UseDorbitFrameworkKestrel(this ConfigureWebHostBuilder builder, ConfigsKestrel configs)
    {
        builder.UseKestrel(options =>
        {
            options.ListenAnyIP(configs.Port);
            if (configs.Https is not null)
            {
                options.ListenAnyIP(configs.Https.Port, x => x.UseHttps(configs.Https.Filename, configs.Https.Password));
            }
        });

        var urls = new List<string>() { $"http://*:{configs.Port}" };

        if (configs.Https is not null)
        {
            urls.Add($"https://*:{configs.Https.Port}");
        }

        builder.UseUrls(urls.ToArray());
        return builder;
    }

    public class ConfigsKestrel
    {
        public int Port { get; init; }

        public ConfigsHttps Https { get; init; }
    }

    public class ConfigsHttps
    {
        public int Port { get; init; }
        public string Filename { get; init; }
        public string Password { get; init; }
    }
}

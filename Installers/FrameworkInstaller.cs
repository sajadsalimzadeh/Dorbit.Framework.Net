using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Security.Principal;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using AutoMapper;
using Dorbit.Framework.Configs;
using Dorbit.Framework.Configs.Abstractions;
using Dorbit.Framework.Converters;
using Dorbit.Framework.Database;
using Dorbit.Framework.Extensions;
using Dorbit.Framework.Middlewares;
using Dorbit.Framework.Services;
using Dorbit.Framework.Services.Abstractions;
using Dorbit.Framework.Services.AppSecurities;
using Microsoft.AspNetCore.Builder;
using Microsoft.AspNetCore.Http;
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

namespace Dorbit.Framework.Installers;

public static class FrameworkInstaller
{
    private static Configs _configs;

    public static IServiceCollection AddDorbitFramework<T>(this IServiceCollection services, Configs configs)
    {
        _configs = configs;

        _configs.SwaggerConfigs.Insert(0, new ConfigSwaggerDoc("all", "All"));
        _configs.SwaggerConfigs.Add(new ConfigSwaggerDoc("framework", "Framework"));

        var wwwrootPath = Path.Combine(AppDomain.CurrentDomain.BaseDirectory, "wwwroot");
        if (!Directory.Exists(wwwrootPath)) Directory.CreateDirectory(wwwrootPath);

        App.MainThread = Thread.CurrentThread;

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

                var swaggerConfigs = _configs.SwaggerConfigs.Where(x => x.Name == docName).ToList();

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

        if (!configs.Namespaces.Contains("Dorbit"))
        {
            configs.Namespaces.Add("Dorbit");
        }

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
            cfg.AddMaps(typeof(FrameworkInstaller).Assembly);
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

        var frameworkDbContextConfiguration =
            configs.DbContextConfiguration ?? (builder => builder.UseInMemoryDatabase("Framework"));
        services.AddDbContextPool<FrameworkDbContext>(frameworkDbContextConfiguration);

        configs.ConfigProject?.Configure(services);
        configs.ConfigFile?.Configure(services);
        configs.ConfigMessageProviders?.Configure(services);
        configs.ConfigLogRequest?.Configure(services);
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

        if (configs.ConfigSecurity is not null)
        {
            configs.ConfigSecurity.Configure(services);

            var securityAssembly = configs.ConfigSecurity.Configuration["Assembly"];
            if (!string.IsNullOrEmpty(securityAssembly))
            {
                var fileName = Path.GetFileName(securityAssembly);
                if (!fileName.EndsWith(".dll", StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException(
                        "Security assembly must be a .dll in the application directory.");

                var baseDir = Path.GetFullPath(AppDomain.CurrentDomain.BaseDirectory);
                var path = Path.GetFullPath(Path.Combine(baseDir, fileName));
                if (!path.StartsWith(baseDir, StringComparison.OrdinalIgnoreCase))
                    throw new InvalidOperationException("Security assembly path is outside the application directory.");

                var assembly = Assembly.LoadFile(path);
                App.Security = new AppSecurityExternal(assembly);
            }
        }

        return services;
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

    public class Configs(IConfiguration configuration)
    {
        public string AutoMapperLicenseKey { get; init; } = configuration["AutoMapper:LicenseKey"];
        public List<string> Namespaces { get; init; } = configuration.GetSection("Namespaces").Get<List<string>>();

        public List<string> AllowedOrigins { get; set; } =
            configuration.GetSection("AllowedOrigins").Get<List<string>>();

        public IConfig<ConfigProject> ConfigProject { get; init; } = configuration.GetConfig<ConfigProject>("Project");
        public IConfig<ConfigFile> ConfigFile { get; init; } = configuration.GetConfig<ConfigFile>("File");

        public IConfig<ConfigMessageProviders> ConfigMessageProviders { get; init; } =
            configuration.GetConfig<ConfigMessageProviders>("MessageProviders");

        public IConfig<ConfigFrameworkSecurity> ConfigSecurity { get; init; } =
            configuration.GetConfig<ConfigFrameworkSecurity>("Security");

        public IConfig<ConfigLogRequest> ConfigLogRequest { get; init; } =
            configuration.GetConfig<ConfigLogRequest>("LogRequest");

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

    public static WebApplication UseDorbit(this WebApplication app)
    {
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

            foreach (var group in _configs.SwaggerConfigs)
            {
                o.SwaggerEndpoint($"/swagger/{group.Name}/swagger.json", group.Title);
            }
        });

        app.UseExceptionHandler("/Error");
        app.UseForwardedHeaders();
        app.UseHsts();

        app.UseMiddleware<ExceptionMiddleware>();
        app.UseMiddleware<CancellationTokenMiddleware>();
        app.UseResponseCaching();
        app.UseResponseCompression();

        var appLifetime = app.Services.GetService<IHostApplicationLifetime>();
        App.StoppingToken = appLifetime.ApplicationStopping;

        return app;
    }

    public static WebApplicationBuilder UseDorbitSerilog(this WebApplicationBuilder builder,
        Action<LoggerConfiguration> configure = null)
    {
        var loggerConfiuration = new LoggerConfiguration()
            .ReadFrom.Configuration(builder.Configuration)
            .Enrich.WithProperty("AppVersion", builder.Configuration.GetValue<string>("Version") ?? "1.0.0");

        configure?.Invoke(loggerConfiuration);

        var logger = loggerConfiuration.CreateLogger();
        builder.Host.UseSerilog(logger);

        return builder;
    }

    public static IServiceCollection AddOData(IServiceCollection services)
    {
        services.AddControllers(typeof(FrameworkInstaller).Assembly)
            .AddODataDefault();

        return services;
    }

    public static WebApplication BuildDorbit(this WebApplicationBuilder builder)
    {
        var app = builder.Build();
        App.ServiceProvider = app.Services;
        App.Current = App.ServiceProvider.GetRequiredService<IApplication>();
        App.MemoryCache = App.ServiceProvider.GetRequiredService<IMemoryCache>();
        App.Mapper = App.ServiceProvider.GetRequiredService<IMapper>();
        App.Security ??= new AppSecurityInternal(App.Current.EncryptionKey);
        return app;
    }

    public static async Task RunWithStartupsAsync(this WebApplication app)
    {
        var startups = app.Services.GetServices<IStartup>();
        foreach (var startup in startups)
        {
            await startup.RunAsync();
        }

        await app.RunAsync();
    }

    public static async Task RunDorbitAsync(this WebApplication app, string[] args)
    {
        App.InMemory = args.Contains("inmemory");
        await app.MigrateAll();

        using (var scope = app.Services.CreateScope())
        {
            var serviceProvider = scope.ServiceProvider;
            var settingService = serviceProvider.GetService<SettingService>();
            await settingService.InitAsync();
        }

        if (args.Contains("cli"))
        {
            await app.RunCliAsync();
        }
        else
        {
            await app.RunWithStartupsAsync();
        }
    }

    public class ConfigSwaggerDoc(string name, string title, string prefixNamespace = null)
    {
        public string Name { get; } = name;
        public string Title { get; } = title;
        public string PrefixNamespace { get; set; } = prefixNamespace;
    }
}
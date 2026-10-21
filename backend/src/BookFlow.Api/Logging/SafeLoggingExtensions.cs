using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Logging;

namespace BookFlow.Api.Logging;

public static class SafeLoggingExtensions
{
    public static ILoggingBuilder AddSafeLogging(this ILoggingBuilder builder)
    {
        var services = builder.Services;

        if (services.Any(s => s.ServiceType == typeof(SafeLoggingMarker)))
        {
            return builder;
        }

        services.AddSingleton<SafeLoggingMarker>();

        var descriptor = services.FirstOrDefault(s => s.ServiceType == typeof(ILoggerFactory));
        if (descriptor != null)
        {
            services.Remove(descriptor);
            services.AddSingleton<ILoggerFactory>(sp =>
            {
                ILoggerFactory inner;
                if (descriptor.ImplementationInstance != null)
                {
                    inner = (ILoggerFactory)descriptor.ImplementationInstance;
                }
                else if (descriptor.ImplementationFactory != null)
                {
                    inner = (ILoggerFactory)descriptor.ImplementationFactory(sp);
                }
                else if (descriptor.ImplementationType != null)
                {
                    inner = (ILoggerFactory)ActivatorUtilities.GetServiceOrCreateInstance(sp, descriptor.ImplementationType);
                }
                else
                {
                    inner = new LoggerFactory();
                }

                return new RedactingLoggerFactory(inner);
            });
        }

        return builder;
    }

    private sealed class SafeLoggingMarker { }
}

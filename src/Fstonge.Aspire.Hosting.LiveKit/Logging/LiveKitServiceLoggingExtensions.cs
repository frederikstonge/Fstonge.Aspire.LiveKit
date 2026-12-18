using Aspire.Hosting.ApplicationModel;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;

namespace Aspire.Hosting;

public static class LiveKitServiceLoggingExtensions
{
        /// <summary>
    /// Configures JSON formatted logging for a LiveKit container resource.
    /// </summary>
    /// <typeparam name="TResource">The type of the LiveKit container resource.</typeparam>
    /// <param name="resourceBuilder">The LiveKit container resource builder.</param>
    /// <returns>The configured resource builder.</returns>
    [AspireExportIgnore(Reason = "Use resource-specific logging exports in generated AppHosts.")]
    public static IResourceBuilder<TResource> WithJsonLogging<TResource>(
        this IResourceBuilder<TResource> resourceBuilder)
        where TResource : LiveKitContainerResource
    {
        ArgumentNullException.ThrowIfNull(resourceBuilder);

        resourceBuilder.Resource.JsonLoggingEnabled = true;
        return resourceBuilder;
    }

    private sealed class StructuredLogForwarderAnnotation : IResourceAnnotation;

    /// <summary>
    /// Enables forwarding structured logs from the LiveKit container to the configured OpenTelemetry (OTLP) log collector.
    /// </summary>
    /// <typeparam name="TResource">The type of the LiveKit container resource.</typeparam>
    /// <param name="resourceBuilder">The LiveKit container resource builder.</param>
    /// <returns>The configured resource builder.</returns>
    [AspireExportIgnore(Reason = "Use resource-specific logging exports in generated AppHosts.")]
    public static IResourceBuilder<TResource> WithStructuredLogs<TResource>(
        this IResourceBuilder<TResource> resourceBuilder)
        where TResource : LiveKitContainerResource
    {
        ArgumentNullException.ThrowIfNull(resourceBuilder);

        var resource = resourceBuilder.Resource;
        resource.JsonLoggingEnabled = true;
        if (resourceBuilder.ApplicationBuilder.ExecutionContext.IsPublishMode)
        {
            return resourceBuilder;
        }

        if (!resource.StructuredLogForwardingEnabled && !resource.Annotations.OfType<StructuredLogForwarderAnnotation>().Any())
        {
            resource.StructuredLogForwardingEnabled = true;
            resource.Annotations.Add(new StructuredLogForwarderAnnotation());

            // Start before Aspire's orchestrator, which can wait for resources or parameter input.
            resourceBuilder.ApplicationBuilder.Services.Insert(0, ServiceDescriptor.Singleton<IHostedService>(serviceProvider =>
                new LiveKitStructuredLogForwarder(
                    resource,
                    serviceProvider.GetRequiredService<ResourceLoggerService>(),
                    serviceProvider.GetRequiredService<ResourceNotificationService>(),
                    serviceProvider.GetRequiredService<IConfiguration>(),
                    serviceProvider.GetRequiredService<ILogger<LiveKitStructuredLogForwarder>>())));
        }

        return resourceBuilder;
    }

    [AspireExportIgnore(Reason = "Use resource-specific logging exports in generated AppHosts.")]
    public static IResourceBuilder<TResource> WithAgentStructuredLogs<TResource>(
        this IResourceBuilder<TResource> resourceBuilder)
        where TResource : IResource
    {
        ArgumentNullException.ThrowIfNull(resourceBuilder);

        var resource = resourceBuilder.Resource;
        if (resource is LiveKitContainerResource containerResource)
        {
            containerResource.JsonLoggingEnabled = true;
            if (resourceBuilder.ApplicationBuilder.ExecutionContext.IsRunMode)
            {
                containerResource.StructuredLogForwardingEnabled = true;
            }
        }

        if (resourceBuilder.ApplicationBuilder.ExecutionContext.IsPublishMode)
        {
            return resourceBuilder;
        }

        if (resource.Annotations.OfType<StructuredLogForwarderAnnotation>().Any())
        {
            return resourceBuilder;
        }

        resource.Annotations.Add(new StructuredLogForwarderAnnotation());

        resourceBuilder.ApplicationBuilder.Services.Insert(0, ServiceDescriptor.Singleton<IHostedService>(serviceProvider =>
            new LiveKitStructuredLogForwarder(
                resource,
                serviceProvider.GetRequiredService<ResourceLoggerService>(),
                serviceProvider.GetRequiredService<ResourceNotificationService>(),
                serviceProvider.GetRequiredService<IConfiguration>(),
                serviceProvider.GetRequiredService<ILogger<LiveKitStructuredLogForwarder>>())));

        return resourceBuilder;
    }
}
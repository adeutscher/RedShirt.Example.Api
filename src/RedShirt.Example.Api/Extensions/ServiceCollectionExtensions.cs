using RedShirt.Example.Api.BackgroundJobs.Cleanup.Extensions;
using RedShirt.Example.Api.BackgroundJobs.Logic.Extensions;
using RedShirt.Example.Api.BackgroundJobs.Runner.Extensions;
using RedShirt.Example.Api.BackgroundJobs.Submission.Implementation.Extensions;
using RedShirt.Example.Api.ClientEvents.Domains.Example.Extensions;
using RedShirt.Example.Api.ClientEvents.Library.Mqtt.Aws.Extensions;
using RedShirt.Example.Api.ClientEvents.Library.Mqtt.Extensions;
using RedShirt.Example.Api.Common.Aws.SsmSecretManager.Extensions;
using RedShirt.Example.Api.Common.Distributed.Extensions;
using RedShirt.Example.Api.Common.Extensions;
using RedShirt.Example.Api.Common.RateLimiting.Extensions;
using RedShirt.Example.Api.Common.SecretManagers.Core.Extensions;
using RedShirt.Example.Api.Connectors.Bar.Implementation.Extensions;
using RedShirt.Example.Api.Connectors.Foo.Implementation.Extensions;
using RedShirt.Example.Api.Core.Extensions;
using RedShirt.Example.Api.DataStores.BackgroundJob.Implementation.Extensions;
using RedShirt.Example.Api.DataStores.Common.DapperMySql.Extensions;
using RedShirt.Example.Api.DataStores.Customer.Implementation.Extensions;
using RedShirt.Example.Api.DataStores.ExampleItem.Extensions;
using RedShirt.Example.Api.DataStores.Order.Extensions;
using RedShirt.Example.Api.DataStores.Product.Implementation.Extensions;
using RedShirt.Example.Api.ExceptionHandlers;
using RedShirt.Example.Api.Upload.Implementation.Extensions;

// scaffold:data-store-usings

namespace RedShirt.Example.Api.Extensions;

internal static class ServiceCollectionExtensions
{
    internal static IServiceCollection ConfigureApiServices(this IServiceCollection serviceCollection,
        IConfigurationRoot configuration)
    {
        return serviceCollection
            .AddLogging()
            .AddSingleton(configuration)
            .AddProblemDetails()
            .AddApiExceptionHandlingOptions(configuration)
            .AddExceptionHandler<ApiExceptionHandler>()
            .AddServerSentEventConnectionLimits(configuration)
            // Host
            ////
            .ConsiderAddingAuthentication(configuration)
            .ConsiderAddingStubAuthorizationScopedResourcePolicies(configuration)
            // Common
            ////
            .AddCommonServices()
            .AddSecretManagerCore(configuration)
            // Secret Manager
            ////
            // To use another secret manager instead of SSM, swap the active line for one of the others
            // (and add its Extensions using). See docs/patterns/secret-manager.md.
            //.AddSecretManagerAzureKeyVault(configuration)
            //.AddSecretManagerDocker(configuration)
            //.AddSecretManagerInfisical(configuration)
            //.AddSecretManagerVault(configuration)
            .AddSecretManagerSsm(configuration)
            // Add distributed services (read: Redis). Note that Redis requires a secret manager for the connection string
            ////
            .AddDistributedServices(configuration)
            // Rate Limiting
            ////
            .ConsiderAddingRateLimitingPolicies(configuration)
            // App-specific
            ////
            .ConfigureApiCore(configuration)
            // Connectors
            .AddFooConnector(configuration)
            .AddBarConnector(configuration)
            // Data Stores
            .AddExampleItem(configuration)
            .AddDapperMySql(configuration) // Add Dapper support for MySQL-based database servers.
            .AddCustomers(configuration) // Customer store via Entity Framework Core (MariaDB / MySQL).
            .AddOrders()
            .AddProducts(configuration)
            .AddUploads(configuration)
            // Expires uploads never completed. Off unless UPLOADS__CLEANUP_ENABLED=true.
            .AddUploadCleanup(configuration)
            // BackgroundJob table via Entity Framework Core. Kept whether jobs run here or in an applied JobWorker.
            .AddBackgroundJobs(configuration)
            // Deletes old finished jobs from that table, also kept with a JobWorker.
            // Off unless BACKGROUND_JOBS__CLEANUP_ENABLED=true.
            .AddBackgroundJobCleanup(configuration)
            // scaffold:data-store-registrations
            // Background jobs
            ////
            // Jobs are recorded in the BackgroundJob table and handed to the in-API runner. To hand them to an applied
            // JobWorker instead, fill in the enqueue point in BackgroundJobSubmitter and remove the two lines below.
            .AddBackgroundJobSubmitter(configuration)
            // Job logic, as an applied JobWorker's Core.Logic project would hold it.
            .AddBackgroundJobLogic()
            // The in-API runner. Switch it off with BACKGROUND_JOBS__RUNNER_ENABLED=false.
            .AddBackgroundJobRunner(configuration)
            .AddMqttClientEvents(configuration)
            .AddAwsMqttClientEvents(configuration)
            .AddExampleClientEventsDomain();
    }
}
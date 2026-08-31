using Azure.Identity;
using Delegation.Function;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;

var host = new HostBuilder()
    .ConfigureFunctionsWorkerDefaults()
    .ConfigureServices(services =>
    {
        services.AddSingleton(DelegationOptions.FromEnvironment());
        services.AddSingleton<DefaultAzureCredential>();
        services.AddHttpClient<KeycloakOidcClient>();
        services.AddHttpClient<ApimUserClient>();
    })
    .Build();

host.Run();
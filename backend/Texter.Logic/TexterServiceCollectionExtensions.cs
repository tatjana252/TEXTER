using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Texter.Logic.Extraction;
using Texter.Logic.Llm;
using Texter.Logic.Mongo;
using Texter.Logic.Sandbox;
using Texter.Logic.Traceability;

namespace Texter.Logic
{
    public static class TexterServiceCollectionExtensions
    {
        public static IServiceCollection AddTexter(this IServiceCollection services, IConfiguration configuration)
        {
            services.Configure<LlmOptions>(configuration.GetSection(LlmOptions.SectionName));
            services.Configure<ConfidenceOptions>(configuration.GetSection(ConfidenceOptions.SectionName));
            services.Configure<SandboxOptions>(configuration.GetSection(SandboxOptions.SectionName));
            services.Configure<DeployOptions>(configuration.GetSection(DeployOptions.SectionName));
            services.Configure<MongoOptions>(configuration.GetSection(MongoOptions.SectionName));
            services.Configure<Projects.ProjectOptions>(configuration.GetSection(Projects.ProjectOptions.SectionName));

            var provider = configuration.GetSection(LlmOptions.SectionName)[nameof(LlmOptions.Provider)];
            if (string.Equals(provider, "Fake", StringComparison.OrdinalIgnoreCase))
                services.AddSingleton<ILlmClient, FakeLlmClient>();
            else
                services.AddHttpClient<ILlmClient, OpenAiClient>();

            services.AddSingleton<ConfidenceClassifier>();

            services.AddScoped<IConceptualModelExtractor, LlmConceptualModelExtractor>();
            services.AddScoped<Refinement.ModelRefiner>();
            services.AddScoped<Query.ErlqAssistant>();
            services.AddSingleton<SandboxDatabase>();
            services.AddSingleton<DatabaseDeployer>();
            services.AddSingleton<MongoStore>();
            services.AddSingleton<Projects.ProjectStore>();
            services.AddScoped<MongoSampleDataGenerator>();
            services.AddScoped<SampleDataGenerator>();
            return services;
        }
    }
}

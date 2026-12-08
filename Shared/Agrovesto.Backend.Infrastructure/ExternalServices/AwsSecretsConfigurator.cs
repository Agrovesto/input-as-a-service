using System;
using System.Collections.Generic;
using System.Text;
using System.Text.Json;
using Amazon;
using Amazon.Runtime;
using Amazon.SecretsManager;
using Amazon.SecretsManager.Model;
using Microsoft.Extensions.Configuration;

namespace Agrovesto.Backend.Infrastructure.ExternalServices
{
    /// <summary>
    /// Loads a JSON secret from AWS Secrets Manager and merges the values into the application's configuration
    /// as in-memory entries so existing configuration lookups work unchanged.
    /// - Secret name is read from configuration key: "AWS:AppSettingsSecretName" (fallback: "agrovesto/appsettings/development").
    /// - AWS region is read from "AWS:Region" or "AWS_REGION"; credentials use the AWS SDK default
    ///   provider chain, which resolves the ECS task role when running in ECS.
    /// </summary>
    public static class AwsSecretsConfigurator
    {
        // Backward-compatible sync wrapper (calls the async implementation)
        public static void AddSecretsToConfiguration(ConfigurationManager configuration)
        {
            // Call the async implementation synchronously for callers that don't await
            AddSecretsToConfigurationAsync(configuration).GetAwaiter().GetResult();
        }

        public static async System.Threading.Tasks.Task AddSecretsToConfigurationAsync(ConfigurationManager configuration)
        {
            if (configuration == null) return;

            var secretName = configuration["AWSConfig:AppSettingsSecretName"] ?? configuration["AWSConfig:AppSettingsSecret"] ?? "agrovesto/appsettings/development";
            if (string.IsNullOrWhiteSpace(secretName)) return;

            var region = configuration["AWS:Region"];
            if (string.IsNullOrWhiteSpace(region))
            {
                region = configuration["AWS_REGION"];
            }
            if (string.IsNullOrWhiteSpace(region))
            {
                region = Environment.GetEnvironmentVariable("AWS_REGION");
            }

            IAmazonSecretsManager client = null;
            try
            {
                // These constructors use the SDK credential chain; in ECS that resolves the task role.
                client = string.IsNullOrWhiteSpace(region)
                    ? new AmazonSecretsManagerClient()
                    : new AmazonSecretsManagerClient(RegionEndpoint.GetBySystemName(region.Trim()));

                var getReq = new GetSecretValueRequest { SecretId = secretName };
                var secretResp = await client.GetSecretValueAsync(getReq).ConfigureAwait(false);

                string secretString = secretResp.SecretString;
                if (string.IsNullOrEmpty(secretString) && secretResp.SecretBinary != null)
                {
                    secretString = Encoding.UTF8.GetString(secretResp.SecretBinary.ToArray());
                }

                if (string.IsNullOrWhiteSpace(secretString)) return;

                using var doc = JsonDocument.Parse(secretString);
                var data = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
                FlattenJsonElement(doc.RootElement, prefix: string.Empty, data);

                // Merge into existing configuration as in-memory collection so lookups like Configuration["Jwt:Key"] work
                configuration.AddInMemoryCollection(data);
            }
            catch (AmazonSecretsManagerException ex)
            {
                // Log AWS-specific errors to standard error so startup problems are visible
                Console.Error.WriteLine($"Unable to load AWS secret '{secretName}': {ex.ErrorCode} - {ex.Message}");
            }
            catch (AmazonServiceException ex)
            {
                Console.Error.WriteLine($"AWS service error when loading secret '{secretName}': {ex.ErrorCode} - {ex.Message}");
            }
            catch (Exception ex)
            {
                // Fail softly: do not throw during configuration build. If secrets are required, app should handle missing values.
                Console.Error.WriteLine($"Failed to load AWS secret '{secretName}': {ex.Message}");
            }
            finally
            {
                client?.Dispose();
            }
        }

        private static void FlattenJsonElement(JsonElement element, string prefix, IDictionary<string, string> result)
        {
            switch (element.ValueKind)
            {
                case JsonValueKind.Object:
                    foreach (var prop in element.EnumerateObject())
                    {
                        var key = string.IsNullOrEmpty(prefix) ? prop.Name : $"{prefix}:{prop.Name}";
                        FlattenJsonElement(prop.Value, key, result);
                    }
                    break;
                case JsonValueKind.Array:
                    int i = 0;
                    foreach (var item in element.EnumerateArray())
                    {
                        var key = string.IsNullOrEmpty(prefix) ? i.ToString() : $"{prefix}:{i}";
                        FlattenJsonElement(item, key, result);
                        i++;
                    }
                    break;
                case JsonValueKind.Null:
                    result[prefix] = null;
                    break;
                default:
                    result[prefix] = element.ToString();
                    break;
            }
        }
    }
}

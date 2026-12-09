using Agrovesto.Backend.Core.Interfaces.Services;
using Microsoft.Extensions.Logging;

namespace Agrovesto.Backend.API.Hosting;

/// <summary>
/// Bridges the legacy application logging abstraction to the host's structured ILogger pipeline.
/// This keeps business logs on JSON stdout so the existing Promtail collector can ingest them.
/// </summary>
public sealed class StructuredApplicationLogService(ILogger<StructuredApplicationLogService> logger) : ILogService
{
    public void Information(string messageTemplate) => Write(LogLevel.Information, null, messageTemplate);
    public void Information<T>(string messageTemplate, T propertyValue) => Write(LogLevel.Information, null, messageTemplate, propertyValue);
    public void Information(string messageTemplate, params object[] propertyValues) => Write(LogLevel.Information, null, messageTemplate, propertyValues);
    public void Information(Exception exception, string messageTemplate) => Write(LogLevel.Information, exception, messageTemplate);
    public void Information<T>(Exception exception, string messageTemplate, T propertyValue) => Write(LogLevel.Information, exception, messageTemplate, propertyValue);
    public void Information(Exception exception, string messageTemplate, params object[] propertyValues) => Write(LogLevel.Information, exception, messageTemplate, propertyValues);

    public void Debug(string messageTemplate) => Write(LogLevel.Debug, null, messageTemplate);
    public void Debug<T>(string messageTemplate, T propertyValue) => Write(LogLevel.Debug, null, messageTemplate, propertyValue);
    public void Debug(string messageTemplate, params object[] propertyValues) => Write(LogLevel.Debug, null, messageTemplate, propertyValues);
    public void Debug(Exception exception, string messageTemplate) => Write(LogLevel.Debug, exception, messageTemplate);
    public void Debug<T>(Exception exception, string messageTemplate, T propertyValue) => Write(LogLevel.Debug, exception, messageTemplate, propertyValue);
    public void Debug(Exception exception, string messageTemplate, params object[] propertyValues) => Write(LogLevel.Debug, exception, messageTemplate, propertyValues);

    public void Error(string messageTemplate) => Write(LogLevel.Error, null, messageTemplate);
    public void Error<T>(string messageTemplate, T propertyValue) => Write(LogLevel.Error, null, messageTemplate, propertyValue);
    public void Error(string messageTemplate, params object[] propertyValues) => Write(LogLevel.Error, null, messageTemplate, propertyValues);
    public void Error(Exception exception, string messageTemplate) => Write(LogLevel.Error, exception, messageTemplate);
    public void Error<T>(Exception exception, string messageTemplate, T propertyValue) => Write(LogLevel.Error, exception, messageTemplate, propertyValue);
    public void Error(Exception exception, string messageTemplate, params object[] propertyValues) => Write(LogLevel.Error, exception, messageTemplate, propertyValues);

    public void Warning(string messageTemplate) => Write(LogLevel.Warning, null, messageTemplate);
    public void Warning<T>(string messageTemplate, T propertyValue) => Write(LogLevel.Warning, null, messageTemplate, propertyValue);
    public void Warning(string messageTemplate, params object[] propertyValues) => Write(LogLevel.Warning, null, messageTemplate, propertyValues);
    public void Warning(Exception exception, string messageTemplate) => Write(LogLevel.Warning, exception, messageTemplate);
    public void Warning<T>(Exception exception, string messageTemplate, T propertyValue) => Write(LogLevel.Warning, exception, messageTemplate, propertyValue);
    public void Warning(Exception exception, string messageTemplate, params object[] propertyValues) => Write(LogLevel.Warning, exception, messageTemplate, propertyValues);

    private void Write(
        LogLevel logLevel,
        Exception? exception,
        string messageTemplate,
        params object?[] propertyValues) =>
        logger.Log(logLevel, exception, messageTemplate, propertyValues);
}

namespace Ripieno.Conversion.Pipeline;

public interface IConversionStep
{
    string Name { get; }
    Task ExecuteAsync(ConversionContext context, IProgress<string>? progress = null, CancellationToken ct = default);
}

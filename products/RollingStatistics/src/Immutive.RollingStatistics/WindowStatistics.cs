namespace Immutive.RollingStatistics;

/// <summary>Statistics of the samples in a window immediately after a push.</summary>
/// <param name="Count">Number of samples present, including non-finite values.</param>
/// <param name="Mean">Arithmetic mean.</param>
/// <param name="SampleVariance">Sum of squared deviations divided by Count − 1, or NaN for a singleton.</param>
/// <param name="Minimum">Least sample.</param>
/// <param name="Maximum">Greatest sample.</param>
public readonly record struct WindowStatistics(
    int Count, double Mean, double SampleVariance, double Minimum, double Maximum);

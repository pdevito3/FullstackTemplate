namespace FullstackTemplate.Server.Resources;

using QueryKit.Configuration;

public class CustomQueryKitConfiguration(Action<QueryKitSettings>? configureSettings = null)
    : QueryKitConfiguration(settings =>
    {
        // A filter that is too long or too deeply nested gets 400, so that one request cannot use a lot of parse time
        settings.MaxInputLength = FilterMaxLength;
        settings.MaxNestingDepth = FilterMaxNestingDepth;
        // The database span copies the SQL text to db.query.text, so a filter value must be a parameter and not a literal.
        settings.ParameterizeFilterValues = true;
        configureSettings?.Invoke(settings);
    })
{
    public const int FilterMaxLength = 2000;
    public const int FilterMaxNestingDepth = 10;
    // Each field of a sort nests one more ThenBy, and EF compiles the nesting with recursion. About two thousand fields overflow the
    // stack of the request thread, which ends the process, so QueryKitInputExtensions refuses a longer sort with 400.
    public const int SortOrderMaxFields = 10;
}

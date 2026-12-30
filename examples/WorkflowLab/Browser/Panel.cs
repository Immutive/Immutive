using Microsoft.AspNetCore.Components;

namespace WorkflowLab;

public abstract class Panel : ComponentBase
{
    [CascadingParameter] public bool Japanese { get; set; }
    protected string T(string japanese, string english) => Japanese ? japanese : english;
    protected static string Download(string csv) => "data:text/csv;charset=utf-8," + Uri.EscapeDataString(csv);
}

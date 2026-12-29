if (args is ["--bench"]) Measure.Run();
else if (args is ["--html", var file]) Demo.Run(file);
else
{
    Demo.Run(null);
    Checks.Run();
}

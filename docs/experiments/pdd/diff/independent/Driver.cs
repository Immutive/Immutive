try
{
    InvariantRegression.Run();
    System.Console.WriteLine("pass");
    return 0;
}
catch (System.Exception exception)
{
    System.Console.WriteLine(exception.GetType().Name + ": " + exception.Message);
    return 3;
}

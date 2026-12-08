using DeskTodoWidget.JobKernel;

var directory = Path.Combine(Path.GetTempPath(), "desk-todo-jobkernel-" + Guid.NewGuid().ToString("N"));
Directory.CreateDirectory(directory);
try
{
    JobKernelChecks.Run(directory);
    Console.WriteLine("job-kernel checks passed");
    return 0;
}
catch (Exception exception)
{
    Console.Error.WriteLine(exception);
    return 1;
}
finally
{
    try { Directory.Delete(directory, recursive: true); } catch (Exception) { }
}

using System.Security.Principal;

namespace GrawlixUtility;

internal static class SignInTask
{
    private static readonly string Sid = WindowsIdentity.GetCurrent().User!.Value;
    private static string Name => $"GrawlixUtility-{Sid}";

    private static dynamic Connect()
    {
        dynamic scheduler = Activator.CreateInstance(Type.GetTypeFromProgID("Schedule.Service", true)!)!;
        scheduler.Connect();
        return scheduler;
    }

    public static void Register(string path)
    {
        const int logonTrigger = 9, execute = 0, interactiveToken = 3, createOrUpdate = 6;
        dynamic scheduler = Connect();
        dynamic task = scheduler.NewTask(0);
        task.Principal.UserId = Sid;
        task.Principal.LogonType = interactiveToken;
        task.Triggers.Create(logonTrigger).UserId = Sid;
        dynamic action = task.Actions.Create(execute);
        action.Path = path;
        action.WorkingDirectory = System.IO.Path.GetDirectoryName(path);
        task.Settings.DisallowStartIfOnBatteries = false;
        task.Settings.StopIfGoingOnBatteries = false;
        task.Settings.ExecutionTimeLimit = "PT0S";
        scheduler.GetFolder(@"\").RegisterTaskDefinition(Name, task, createOrUpdate, Sid, null, interactiveToken, null);
    }

    public static void Remove()
    {
        dynamic folder = Connect().GetFolder(@"\");
        try { folder.DeleteTask(Name, 0); }
        catch (System.IO.FileNotFoundException) { } // Already removed in Task Scheduler.
    }
}

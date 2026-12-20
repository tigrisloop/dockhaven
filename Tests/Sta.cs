namespace Dockhaven.Tests;

/// <summary>Runs a test body that needs WPF on its own STA thread and rethrows what it threw.</summary>
internal static class Sta
{
    internal static void Run(Action body)
    {
        Exception? failure = null;
        var thread = new Thread(() => { try { body(); } catch (Exception ex) { failure = ex; } });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        thread.Join();
        if (failure is not null) throw new Xunit.Sdk.XunitException(failure.ToString());
    }
}

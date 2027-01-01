using ControlCenter.Core.Tweaks;
using ControlCenter.Infrastructure;

namespace ControlCenter.App;

public static class Program
{
    /// <summary>The elevated helper is the same file, but leaves before any part of the interface loads.</summary>
    [STAThread]
    public static int Main(string[] args)
    {
        if (args.Contains(MachineRequest.Switch))
        {
            return (int)MachineTweakHelper.Run(args);
        }

        var app = new App();
        app.InitializeComponent();
        return app.Run();
    }
}

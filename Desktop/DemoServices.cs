#if DEMO
// The demo is built without the actual IPC client, startup manager or decoders.
// Any accidental call to a non-visual path fails closed.
using System;
using System.Threading;
using System.Threading.Tasks;
namespace Aeris
{
    internal sealed class Bridge : IDisposable
    {
        public event Action<Headset> Changed { add {} remove {} }
        public event Action<string> Failed { add {} remove {} }
        public event Action Exiting { add {} remove {} }
        public void Start()=>throw new NotSupportedException();
        public void Dispose(){}
        public Task Command(string op,int value=0,string text=null)=>throw new NotSupportedException();
        public Task<string> Tone(string action,string data="")=>throw new NotSupportedException();
    }
    internal static class EngineHost
    {
        public static bool IsRunning=>false;
        public static bool Startup {get=>false;set=>throw new NotSupportedException();}
        public static Task EnsureAsync()=>throw new NotSupportedException();
        public static Task WaitForExitAsync()=>throw new NotSupportedException();
    }
    internal static class LocalClip
    {
        public const string Filter="";
        public static Task<double> Duration(string path,CancellationToken token)=>throw new NotSupportedException();
        public static Task<float[]> Read(string path,double start,CancellationToken token)=>throw new NotSupportedException();
    }
}
#endif

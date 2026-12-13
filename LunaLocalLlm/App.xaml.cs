using System.IO.Pipes;
using System.Threading;
using System.Windows;
namespace LunaLocalLlm;
public partial class App : System.Windows.Application { const string MutexName="BrainBox.SingleInstance.v1",PipeName="BrainBox.Activate.v1"; Mutex? mutex; CancellationTokenSource? cancel; bool ownsMutex;
 protected override void OnStartup(StartupEventArgs e){mutex=new Mutex(true,MutexName,out var first);if(!first){ActivateExisting();mutex.Dispose();mutex=null;Shutdown();return;}ownsMutex=true;base.OnStartup(e);MainWindow=new MainWindow();MainWindow.Show();cancel=new();_ = ListenAsync(cancel.Token);}
 async Task ListenAsync(CancellationToken token){while(!token.IsCancellationRequested){try{await using var pipe=new NamedPipeServerStream(PipeName,PipeDirection.In,1,PipeTransmissionMode.Byte,PipeOptions.Asynchronous);await pipe.WaitForConnectionAsync(token);await Dispatcher.InvokeAsync(()=>((MainWindow)MainWindow!).RestoreFromTray());}catch(OperationCanceledException){break;}catch{await Task.Delay(150,token);}}}
 static void ActivateExisting(){try{using var pipe=new NamedPipeClientStream(".",PipeName,PipeDirection.Out);pipe.Connect(700);}catch{}}
 protected override void OnExit(ExitEventArgs e){cancel?.Cancel();cancel?.Dispose();if(ownsMutex)mutex?.ReleaseMutex();mutex?.Dispose();base.OnExit(e);}}

using System.Text;
using SnapIt.Tool;

try
{
    Console.OutputEncoding = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
}
catch (IOException)
{
    // No console to configure; the output goes somewhere else
}

bool color = App.UseColor(Console.IsOutputRedirected, Environment.GetEnvironmentVariable("NO_COLOR"));
return App.Run(args, Console.Out, Console.Error, color, Environment.CurrentDirectory);

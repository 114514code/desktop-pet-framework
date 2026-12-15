# 重新编译控制台

控制台 `dsh-pet.exe` 由 `PetCenter.cs` 与 `PetPackInstaller.cs` 用 .NET Framework 自带的 C# 编译器编译（C# 5 语法，无需 Visual Studio）。

在 `source\console\` 目录打开普通权限命令行：

```cmd
set CSC=C:\Windows\Microsoft.NET\Framework64\v4.0.30319\csc.exe

%CSC% /nologo /target:winexe /optimize+ /codepage:65001 ^
  /win32icon:..\..\pet-center\dsh-pet.ico ^
  /out:dsh-pet.build.exe ^
  /r:System.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll ^
  /r:System.Web.Extensions.dll /r:System.IO.Compression.dll ^
  /r:System.IO.Compression.FileSystem.dll ^
  PetCenter.cs PetPackInstaller.cs
```

- 编译前先退出正在运行的控制台（托盘右键「退出」），否则无法覆盖 exe。
- 把生成的 `dsh-pet.build.exe` 复制为包根目录的 `dsh-pet.exe` 即可。
- 图标路径按包内 `pet-center\dsh-pet.ico` 位置；如把源码单独拷出编译，请按实际位置调整 `/win32icon:`。
- 源码中的路径均以 `AppDomain.CurrentDomain.BaseDirectory` 为根，移动到任意目录无需改代码；开机自启计划任务会用当前 exe 的完整路径重新生成。

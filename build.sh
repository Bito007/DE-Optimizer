#!/bin/bash
set -e
cd "$(dirname "$0")"
R=/usr/lib/mono/4.8-api
mkdir -p out
dotnet /usr/lib/dotnet/sdk/8.0.134/Roslyn/bincore/csc.dll -nologo -noconfig -nostdlib -langversion:latest -optimize+ \
  -target:winexe -platform:anycpu -out:out/DEOptimizer.exe -win32manifest:src/app.manifest -win32icon:src/app.ico \
  -r:$R/mscorlib.dll -r:$R/System.dll -r:$R/System.Core.dll -r:$R/System.Windows.Forms.dll -r:$R/System.Drawing.dll \
  -r:$R/System.Management.dll -r:$R/System.ServiceProcess.dll -r:$R/Facades/System.Runtime.dll \
  \
  -nowarn:CS1701,CS1702 \
  $(find src -name '*.cs')
cp src/app.config out/DEOptimizer.exe.config

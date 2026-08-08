# Copilot instructions

## Publishing

- Publish the application as a framework-dependent Windows x64 bundle by default.
- Use:
  `dotnet publish AzureCostAlert\AzureCostAlert.csproj --configuration Release --runtime win-x64 --self-contained false -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=None -p:DebugSymbols=false --output dist-framework`
- Do not use self-contained publishing unless the user explicitly requests a build that includes the .NET runtime.

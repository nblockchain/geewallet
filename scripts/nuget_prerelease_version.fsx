#r "nuget: Fsdk, Version=0.9.99--date20261118-1128.git-c7ee052"

open System
open Fsdk

match fsi.CommandLineArgs with
| [| _; baseVersion |] ->
    Console.WriteLine(Network.GetNugetPrereleaseVersionFromBaseVersion baseVersion)
| _ ->
    failwith "Usage: dotnet fsi scripts/nuget_prerelease_version.fsx <base-version>"

It is assumed that by contributing to this repository (or any repository
under the [nblockchain github org](https://github.com/nblockchain/)) in the
form of PullRequests, you grant the intellectual property of
your contribution under the terms of the MIT licence. If you don't wish to
comply with this policy, you can keep a fork in your github account.

Please read our [F# Coding Style](https://github.com/nblockchain/conventions/blob/master/docs/FSharpStyleGuide.md),
our [Workflow guidelines](https://github.com/nblockchain/conventions/blob/master/docs/WorkflowGuidelines.md)
and our [Dev Roadmap](docs/DevRoadmap.md).

## NuGet publishing setup

The `gwallet` tool and the `GWallet.Backend` .NET Standard 2.0 library are
published via [NuGet Trusted Publishing](https://learn.microsoft.com/en-us/nuget/nuget-org/trusted-publishing) from tag pushes and pushes to `stable`. To
configure it for a new user to be able to publish the package(s):

1. In the `nuget.org` GitHub Actions environment, set `NUGET_USER` to the
   NuGet.org profile name (not the email address) of an account authorized to
   publish both packages.
2. In NuGet.org, configure Trusted Publishing under **Federated Credentials**
   with repository owner `nblockchain`, repository `geewallet`, workflow file
   `CI.yml`, and environment `nuget.org`. Allow publishing new versions of
   both `gwallet` and `GWallet.Backend`.

No long-lived `NUGET_API_KEY` secret is needed.

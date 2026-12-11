It is assumed that by contributing to this repository (or any repository
under the [nblockchain github org](https://github.com/nblockchain/)) in the
form of PullRequests, you grant the intellectual property of
your contribution under the terms of the MIT licence. If you don't wish to
comply with this policy, you can keep a fork in your github account.

Please read our [F# Coding Style](https://github.com/nblockchain/conventions/blob/master/docs/FSharpStyleGuide.md),
our [Workflow guidelines](https://github.com/nblockchain/conventions/blob/master/docs/WorkflowGuidelines.md)
and our [Dev Roadmap](docs/DevRoadmap.md).

## NuGet publishing setup

`gwallet` is published via [NuGet Trusted Publishing](https://learn.microsoft.com/en-us/nuget/nuget-org/trusted-publishing)
from tag pushes and pushes to `stable` in `nblockchain/geewallet`. To enable it:

1. Create the `nuget.org` GitHub Actions environment and set its `NUGET_USER`
   secret to your NuGet.org profile name (not your email address).
2. In NuGet.org, add a Trusted Publishing policy under **Federated Credentials**
   with repository owner `nblockchain`, repository `geewallet`, workflow file
   `CI.yml`, and environment `nuget.org`. Scope the policy to `gwallet` and allow
   publishing new versions (and new packages for the initial upload).

No long-lived `NUGET_API_KEY` secret is needed.

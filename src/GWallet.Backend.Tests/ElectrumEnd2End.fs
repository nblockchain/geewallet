namespace GWallet.Backend.Tests

open System
open System.Net

open NUnit.Framework
open ElectrumSharp

[<AutoOpen>]
module internal ElectrumEnd2EndInternals =
    let private requestIdRegex = Text.RegularExpressions.Regex "\"id\"\s*:\s*(\d+)"

    // echoes the "id" of the given request inside a response template containing "{id}",
    // because StreamJsonRpc drops (and eventually disconnects upon) responses whose id
    // doesn't match the id it sent
    let WithIdFromRequest (request: string) (responseTemplate: string): string =
        let matchedId = requestIdRegex.Match request
        let idStr =
            if matchedId.Success then
                matchedId.Groups.[1].Value
            else
                // StreamJsonRpc didn't send an id (shouldn't happen), any answer will be
                // discarded anyway
                "0"
        responseTemplate.Replace("{id}", idStr)

type private RequestAndResponse =
    {
        Request: string
        Response: string
    }

type private Session =
    {
        Requests: ResizeArray<RequestAndResponse>
    }
    static member Empty = { Requests = ResizeArray() }

type private FakeServer() =
    let sessions = ResizeArray()

    member self.Sessions = sessions.ToArray()

    // emulates a whole electrum server, connection by connection (ElectrumSharp opens a new TCP
    // connection per request), until the given listener is stopped
    static member internal Run
        (listener: Sockets.TcpListener)
        (shutdownRequested: Threading.CancellationToken)
        (respond: string -> Option<string>) =
        let server = FakeServer()
        
        async {
            try
                while true do
                    do! server.FakeServerConnection listener respond
            with
            | _ when shutdownRequested.IsCancellationRequested ->
                // the listener was deliberately stopped by the test, nothing to report
                ()
            | ex -> Console.Error.WriteLine (sprintf "Server Error: %s" (ex.ToString()))
        }
        |> Fsdk.FSharpUtil.WithTimeout(TimeSpan.FromSeconds 5.0)
        |> Async.Ignore
        |> Async.StartImmediate

        server

    // emulates the server side of one electrum connection: reads requests and answers each of them
    // with the fake response template returned by the given function, until the client disconnects
    member private self.FakeServerConnection 
        (listener: Sockets.TcpListener)
        (respond: string -> Option<string>) =
        async {
            let! client = listener.AcceptTcpClientAsync() |> Async.AwaitTask
            use stream = client.GetStream()
            use reader = new System.IO.StreamReader(stream)
            use writer = new System.IO.StreamWriter(stream)
            writer.AutoFlush <- true
            let mutable clientDisconnected = false
            let session = Session.Empty
            while not clientDisconnected do
                let! request = reader.ReadLineAsync() |> Async.AwaitTask
                if isNull request then
                    clientDisconnected <- true
                else
                    match respond request with
                    | Some responseTemplate ->
                        let response = WithIdFromRequest request responseTemplate
                        do! writer.WriteLineAsync(response) |> Async.AwaitTask
                        session.Requests.Add { Request = request; Response = response }
                    | None ->
                        Console.Error.WriteLine (sprintf "Fake electrum server doesn't know how to answer this request: %s" request)
            sessions.Add session
        }

[<TestFixture>]
#if LEGACY_FRAMEWORK
[<Ignore("These tests hang on legacy platform")>]
#endif
type ElectrumEnd2End() =
    // just to let the client get past the handshake that ElectrumSharp does on creation
    let serverVersionResponse = "{\"id\":{id},\"jsonrpc\":\"2.0\",\"result\":[\"Fulcrum 2.1.1\",\"1.4\"]}"
    
    member private self.CreateTestListener() =
        let listener = new Sockets.TcpListener(IPAddress.IPv6Loopback, 0)
        listener.Server.SetSocketOption(Sockets.SocketOptionLevel.IPv6,
                                        Sockets.SocketOptionName.IPv6Only, false)
        listener.Start()
        let port = uint32 (listener.LocalEndpoint :?> IPEndPoint).Port
        listener, port

    member private self.CreateElectrumSharpClient(port: uint32) =
        Electrum.CreateClient (IPAddress.IPv6Loopback.ToString()) port (TimeSpan.FromSeconds 30.0) "geewallet"   

    [<Test>]
    // test for bug https://github.com/nblockchain/geewallet/issues/316
    member self.``hitting the NRE reported by the user``() =
        let fakeResponse =
            "{\"jsonrpc\":\"2.0\",\"method\":\"blockchain.relayfee\"" +
            String.replicate 511 " " +
            "\n}"

        let listener, port = self.CreateTestListener()

        let respondToRequest (request: string) =
            if request.Contains "server.version" then
                Some serverVersionResponse
            else
                Some fakeResponse

        use shutdown = new Threading.CancellationTokenSource()
        let _server = FakeServer.Run listener shutdown.Token respondToRequest

        let mutable response: Option<BlockchainScriptHashGetBalanceResult> = None

        let ex =
            try
                async {
                    let! stratumClient = self.CreateElectrumSharpClient port
                    let! res = stratumClient.BlockchainScriptHashGetBalance "someaddress"
                    response <- Some res
                }
                |> Async.RunSynchronously
                |> ignore
                None
            with
            | exn -> Some exn

        match ex, response with
        | Some ex, _ ->
            let exceptionTypeName = ex.GetType().Name

            let properlyTypedException =
                (exceptionTypeName <> "Exception") &&
                (not (exceptionTypeName.StartsWith "NullReference"))
            Assert.That(
                properlyTypedException,
                Is.True,
                sprintf
                    "Exception received (of type %s) must be a specific communication error, not a NullReferenceException"
                    exceptionTypeName
            )
            Assert.That(
                ex :? CommunticationFailedException,
                Is.True,
                sprintf
                    "Exception received (of type %s) should be an ElectrumSharp CommunticationFailedException, message: %s"
                    exceptionTypeName
                    ex.Message
            )
        | None, None -> Assert.Fail "Impossible to get no response and no exception"
        | None, Some res ->
            Assert.Fail (
                sprintf
                    "Should have failed, but we got a response with this Confirmed balance: %s"
                    (res.Confirmed.ToString())
            )

        listener.Stop()
        shutdown.Cancel()

    [<Test>]
    member self.``End2End test of a correct interaction returning balance successfully``() =
        let balanceResponse = "{\"id\":{id}, \"result\": {\"confirmed\": 12345, \"unconfirmed\": 6789}}"

        let listener, port = self.CreateTestListener()

        let respondToRequest (request: string) =
            if request.Contains "server.version" then
                Some serverVersionResponse
            elif request.Contains "blockchain.scripthash.get_balance" then
                Some balanceResponse
            else
                None

        use shutdown = new Threading.CancellationTokenSource()
        let _server = FakeServer.Run listener shutdown.Token respondToRequest

        let electrumSharpClientJob = self.CreateElectrumSharpClient(port)

        try
            async {
                let! electrumSharpClient = electrumSharpClientJob
                let! version = electrumSharpClient.ServerVersion "geewallet" (Version "1.4")
                Assert.That(version, Is.EqualTo(Version "1.4"),
                    sprintf "Expected protocol version 1.4 but got %s" (version.ToString()))
                let! balance = electrumSharpClient.BlockchainScriptHashGetBalance "someaddress"
                Assert.That(balance.Confirmed, Is.EqualTo(12345L),
                    sprintf "Expected confirmed balance 12345 but got %d" balance.Confirmed)
                Assert.That(balance.Unconfirmed, Is.EqualTo(6789L),
                    sprintf "Expected unconfirmed balance 6789 but got %d" balance.Unconfirmed)
            }
            |> Async.RunSynchronously
        finally
            shutdown.Cancel()
            listener.Stop()

    [<Test>]
    member self.``ElectrumSharp sends server version before each request in a single session``() =
        let balanceResponse = "{\"id\":{id}, \"result\": {\"confirmed\": 12345, \"unconfirmed\": 6789}}"

        let listener, port = self.CreateTestListener()

        let respondToRequest (request: string) =
            if request.Contains "server.version" then
                Some serverVersionResponse
            elif request.Contains "blockchain.scripthash.get_balance" then
                Some balanceResponse
            else
                None

        use shutdown = new Threading.CancellationTokenSource()
        let server = FakeServer.Run listener shutdown.Token respondToRequest

        let electrumSharpClientJob = self.CreateElectrumSharpClient(port)

        try
            async {
                let! electrumSharpClient = electrumSharpClientJob
                let! _ = electrumSharpClient.BlockchainScriptHashGetBalance "someaddress"

                Assert.AreEqual(server.Sessions.Length, 1)
                Assert.AreEqual(server.Sessions.[0].Requests.Count, 2)
                Assert.IsTrue(server.Sessions.[0].Requests.[0].Request.Contains "server.version")
                Assert.IsTrue(server.Sessions.[0].Requests.[1].Request.Contains "blockchain.scripthash.get_balance")

                let! _ = electrumSharpClient.ServerVersion "geewallet" (Version "1.4")
                Assert.AreEqual(server.Sessions.Length, 2)
                Assert.AreEqual(server.Sessions.[1].Requests.Count, 1)
                Assert.IsTrue(server.Sessions.[1].Requests.[0].Request.Contains "server.version")
            }
            |> Async.RunSynchronously
        finally
            shutdown.Cancel()
            listener.Stop()

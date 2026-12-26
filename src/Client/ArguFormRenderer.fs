namespace PulseTrade.Comm.Spa.Dynamic.Client

open System
open WebSharper
open WebSharper.JavaScript
open WebSharper.JavaScript.Dom

[<JavaScript>]
type ArguFormFieldDto =
    { name: string
      label: string
      kind: string
      arguName: string
      options: string[]
      items: ArguFormFieldDto[] }

[<JavaScript>]
type ArguFormUnionCaseDto =
    { name: string
      label: string
      arguName: string
      fields: ArguFormFieldDto[] }

[<JavaScript>]
type ArguFormSchemaDto =
    { schema: string
      formMode: string
      duTypeName: string
      unionCases: ArguFormUnionCaseDto[] }

[<JavaScript>]
type SduiFormOptionDto =
    { value: string
      label: string }

[<JavaScript>]
type SduiFormNodeDto =
    { ``type``: string
      id: string
      title: string
      label: string
      kind: string
      binding: string
      arguName: string
      defaultValues: string[]
      children: SduiFormNodeDto[]
      options: SduiFormOptionDto[]
      items: SduiFormNodeDto[] }

[<JavaScript>]
type SduiFormDocumentDto =
    { schema: string
      version: string
      documentId: string
      surface: string
      duTypeName: string
      nodes: SduiFormNodeDto[]
      arguFormSchema: ArguFormSchemaDto }

[<JavaScript>]
type DynamicArguMetadataDto =
    { dynamicArguSchemas: ArguFormSchemaDto[]
      dynamicFormDocuments: SduiFormDocumentDto[] }

[<JavaScript>]
type ClientExtensionRegistrationDto =
    { extensionId: string
      displayName: string
      metadataJson: string
      scriptUrls: string[]
      appendPageShapes: obj[] }

[<JavaScript>]
type AddKeyContextDto =
    { shape: string
      defaultKey: string
      submitKey: obj -> unit
      cancelKey: unit -> unit
      setKeyJson: obj -> unit }

[<JavaScript>]
type AppendInputContextDto =
    { shape: string
      selectedKeyJson: string
      selectedKeys: string[]
      keyParts: string[]
      actorAddress: string
      duTypeName: string
      unionCaseNames: string[]
      valueText: string
      setValue: obj -> unit
      submit: obj -> unit
      composerMode: string
      setComposerMode: obj -> unit }

[<JavaScript>]
type KeySubmitPayloadDto =
    { keys: string[]
      displayName: string }

[<JavaScript>]
type AppendSubmitPayloadDto =
    { rawArgu: string
      duTypeName: string
      unionCaseName: string
      keyJson: string }

[<JavaScript>]
type ResolveTargetRequestDto =
    { keys: string[] }

[<JavaScript>]
type ResolveTargetReplyDto =
    { ok: bool
      error: string
      actorAddress: string
      templateKey: string
      canonicalArgString: string
      document: SduiFormDocumentDto }

[<JavaScript>]
module ClientRawArguCodec =
    let asText (value: string) =
        if isNull value then "" else value

    let arrayOrEmpty (values: 'T[]) =
        if isNull (box values) then [||] else values

    let quoteArg value =
        let text = asText value

        if text.Length = 0 then
            "\"\""
        elif text |> Seq.exists Char.IsWhiteSpace || text.Contains("\"") then
            "\"" + text.Replace("\\", "\\\\").Replace("\"", "\\\"") + "\""
        else
            text

    let appendFieldParts (parts: ResizeArray<string>) (field: ArguFormFieldDto) (values: string[]) =
        let values =
            values
            |> arrayOrEmpty
            |> Array.map asText
            |> Array.map _.Trim()
            |> Array.filter (fun value -> value.Length > 0)

        match asText field.kind with
        | "bool" ->
            values
            |> Array.tryHead
            |> Option.map _.ToLower()
            |> Option.iter (fun value ->
                if value = "true" || value = "1" || value = "yes" then
                    parts.Add(asText field.arguName))
        | "bool-value" ->
            values
            |> Array.tryHead
            |> Option.iter (fun value ->
                parts.Add(asText field.arguName)
                parts.Add(quoteArg value))
        | "list" ->
            if values.Length > 0 then
                parts.Add(asText field.arguName)
                values |> Array.iter (quoteArg >> parts.Add)
        | "tuple" ->
            if values.Length > 0 then
                parts.Add(asText field.arguName)
                values |> Array.iter (quoteArg >> parts.Add)
        | _ ->
            values
            |> Array.tryHead
            |> Option.iter (fun value ->
                parts.Add(asText field.arguName)
                parts.Add(quoteArg value))

    let buildRawArguFromValues (fields: (ArguFormFieldDto * string[])[]) =
        let parts = ResizeArray<string>()

        fields
        |> arrayOrEmpty
        |> Array.iter (fun (field, values) -> appendFieldParts parts field values)

        String.Join(" ", parts)

[<JavaScript>]
module ArguComposerDraft =
    let resolveKeys (keys: string[]) (draft: string) =
        match keys with
        | [| actor; template; _ |] when not (String.IsNullOrEmpty draft) ->
            [| actor; template; draft |]
        | _ -> Array.copy keys

[<JavaScript>]
module ArguFormDefaultOccurrences =
    let group (entries: (string * string[])[]) : Map<string, string[][]> =
        entries
        |> Array.groupBy fst
        |> Array.map (fun (binding, occurrences) -> binding, occurrences |> Array.map snd)
        |> Map.ofArray

    let reader (defaultMap: Map<string, string[][]>) : string -> string -> string[] =
        let mutable offsets = Map.empty<string, int>

        fun caseName fieldName ->
            let binding = caseName + "." + fieldName

            match defaultMap |> Map.tryFind binding with
            | None -> [||]
            | Some occurrences ->
                let offset = offsets |> Map.tryFind binding |> Option.defaultValue 0

                if offset >= occurrences.Length then
                    [||]
                else
                    offsets <- offsets |> Map.add binding (offset + 1)
                    occurrences.[offset]

[<JavaScript>]
module ArguFormRenderer =
    let doc = JS.Document
    let mutable schemas: ArguFormSchemaDto[] = [||]
    let mutable documents: SduiFormDocumentDto[] = [||]

    let asText (value: string) =
        if isNull value || JS.TypeOf(box value) = JS.Kind.Undefined then "" else value

    let isBlank value =
        String.IsNullOrWhiteSpace(asText value)

    let arrayOrEmpty (values: 'T[]) =
        if isNull (box values) || JS.TypeOf(box values) = JS.Kind.Undefined then [||] else values

    let element tag className textValue =
        let node = doc.CreateElement tag

        if not (isBlank className) then
            node.ClassName <- className

        if not (isNull textValue) then
            node.TextContent <- textValue

        node

    let setTestId id (node: #Element) =
        if not (isBlank id) then
            node.SetAttribute("data-testid", id)

        node

    let append (parent: Node) (children: Node[]) =
        children |> Array.iter (fun child -> parent.AppendChild child |> ignore)
        parent

    let input inputType className testId =
        let node = doc.CreateElement("input") :?> HTMLInputElement
        node.SetAttribute("type", inputType)
        node.ClassName <- className
        setTestId testId node |> ignore
        node

    let elementValue (node: #Element) =
        (node |> As<HTMLInputElement>).Value

    let setElementValue (node: #Element) value =
        (node |> As<HTMLInputElement>).Value <- value

    let queryInputs (root: #Element) selector =
        let nodes = root.QuerySelectorAll(selector)

        [| for index in 0 .. int nodes.Length - 1 do
               yield nodes.Item(index) |> As<HTMLInputElement> |]

    let button className testId label =
        let node = element "button" className label
        node.SetAttribute("type", "button")
        setTestId testId node |> ignore
        node

    let label text =
        element "label" "dynamic-argu-label" text

    let decodeJson<'T> text =
        JSON.Parse(asText text) |> As<'T>

    let tryDecodeJson<'T> text =
        try
            Some(decodeJson<'T> text)
        with _ ->
            None

    let errorMessage (error: obj) =
        if isNull error then
            "unknown error"
        else
            string error

    let postJson<'TRequest, 'TReply> url (body: 'TRequest) (onOk: 'TReply -> unit) onError =
        let headers = Headers()
        headers.Set("Content-Type", "application/json")

        let options = RequestOptions()
        options.Method <- "POST"
        options.Headers <- headers
        options.Body <- JSON.Stringify(body)

        let promise =
            JS.Window.Fetch(url, options)
                .Then<unit>(System.Func<Response, Promise<unit>>(fun response ->
                    response.Text()
                        .Then<unit>(System.Func<string, unit>(fun responseBody ->
                            if response.Ok then
                                let text = if isBlank responseBody then "{}" else responseBody
                                onOk (decodeJson<'TReply> text)
                            else
                                onError (if isBlank responseBody then $"POST {url} {response.Status}" else responseBody)))))

        promise.Catch<unit>(System.Func<obj, unit>(fun error -> onError (errorMessage error))) |> ignore

    let keyPartsFromJson text =
        match tryDecodeJson<string[]> text with
        | Some values -> values |> arrayOrEmpty |> Array.map asText
        | None ->
            match tryDecodeJson<string> text with
            | Some value when not (isBlank value) -> [| value |]
            | _ -> [||]

    let upsertSchema (schema: ArguFormSchemaDto) =
        if not (isNull (box schema)) && not (isBlank schema.duTypeName) then
            schemas <-
                Array.append
                    (schemas |> Array.filter (fun existing -> asText existing.duTypeName <> asText schema.duTypeName))
                    [| schema |]

    let upsertDocument (document: SduiFormDocumentDto) =
        if not (isNull (box document)) && not (isBlank document.documentId) then
            documents <-
                Array.append
                    (documents |> Array.filter (fun existing -> asText existing.documentId <> asText document.documentId))
                    [| document |]

            if not (isNull (box document.arguFormSchema)) then
                upsertSchema document.arguFormSchema

    let loadSchemasFromManifest () =
        let node = doc.GetElementById("ptc-comm-client-extensions")

        if not (isNull node) && not (isBlank node.TextContent) then
            match tryDecodeJson<ClientExtensionRegistrationDto[]> node.TextContent with
            | None -> ()
            | Some extensions ->
                extensions
                |> arrayOrEmpty
                |> Array.iter (fun extension ->
                    if not (isNull (box extension)) && not (isBlank extension.metadataJson) then
                        match tryDecodeJson<DynamicArguMetadataDto> extension.metadataJson with
                        | Some metadata ->
                            metadata.dynamicArguSchemas
                            |> arrayOrEmpty
                            |> Array.iter upsertSchema

                            metadata.dynamicFormDocuments
                            |> arrayOrEmpty
                            |> Array.iter upsertDocument
                        | None -> ())

    let tryFindSchema (duTypeName: string) =
        schemas
        |> Array.tryFind (fun schema -> asText schema.duTypeName = asText duTypeName)

    let tryFindDocument documentId =
        documents
        |> Array.tryFind (fun document -> asText document.documentId = asText documentId)

    let isActorAddress value =
        let text = asText value |> _.Trim()
        let lower = text.ToLower()
        text.StartsWith("/")
        || lower.StartsWith("akka.")
        || lower.StartsWith("akka://")

    let isRegisteredArguSchema value =
        tryFindSchema value |> Option.isSome

    let explicitTargetMarker = "target-v1"

    let isExplicitTargetMarker value =
        asText value |> _.Trim().ToLower() = explicitTargetMarker

    let isExplicitTargetKey (keyParts: string[]) =
        let keyParts = arrayOrEmpty keyParts |> Array.map asText
        keyParts.Length >= 4 && isExplicitTargetMarker keyParts[1]

    let normalizeDynamicTargetKeyParts (keyParts: string[]) =
        let keyParts = arrayOrEmpty keyParts |> Array.map asText

        if isExplicitTargetKey keyParts then
            keyParts
        elif keyParts.Length = 3 then
            let first = keyParts[0]
            let second = keyParts[1]
            let third = keyParts[2]

            if (not (isActorAddress first)) && isActorAddress second && isRegisteredArguSchema third then
                [| second; third; first |]
            else
                keyParts
        else
            keyParts

    let dynamicTypeNameFromKeyParts (keyParts: string[]) =
        let keyParts = normalizeDynamicTargetKeyParts keyParts

        if isExplicitTargetKey keyParts && keyParts.Length > 3 then
            asText keyParts[3]
        elif keyParts.Length > 1 then
            asText keyParts[1]
        else
            ""

    let dynamicCanonicalArgFromKeyParts (keyParts: string[]) =
        let keyParts = normalizeDynamicTargetKeyParts keyParts

        if isExplicitTargetKey keyParts && keyParts.Length > 4 then
            asText keyParts[4]
        elif keyParts.Length > 2 then
            asText keyParts[2]
        else
            ""

    let resolveKeyPartsFromSelectedKey (keyParts: string[]) =
        let keyParts = normalizeDynamicTargetKeyParts keyParts

        if isExplicitTargetKey keyParts then
            let targetAddress = if keyParts.Length > 2 then asText keyParts[2] else ""
            let typeName = if keyParts.Length > 3 then asText keyParts[3] else ""
            let canonicalArg = if keyParts.Length > 4 then asText keyParts[4] else ""

            [| targetAddress; typeName; canonicalArg |]
            |> Array.filter (not << isBlank)
        else
            keyParts

    let keyJsonForSubmit (keyParts: string[]) =
        JSON.Stringify(keyParts)

    let quoteArg value =
        ClientRawArguCodec.quoteArg value

    let appendFieldParts (parts: ResizeArray<string>) (field: ArguFormFieldDto) (values: string[]) =
        ClientRawArguCodec.appendFieldParts parts field values

    let errorNode message =
        let root = element "div" "dynamic-argu-error" message |> setTestId "dynamic-argu-error"
        root.SetAttribute("role", "alert")
        root

    let schemaKeys () =
        schemas
        |> Array.map _.duTypeName
        |> Array.filter (not << isBlank)
        |> Array.sort

    let documentKeys () =
        documents
        |> Array.map _.documentId
        |> Array.filter (not << isBlank)
        |> Array.sort

    let renderAddKey (ctx: obj) =
        let context = ctx |> As<AddKeyContextDto>
        let shape = asText context.shape |> _.ToLower()

        let supportsTarget =
            shape = "actor-dynamic-target"
            || shape = "actor-argu-target"
            || shape = "actor-argu"

        let supportsProxy =
            shape = "actor-dynamic-proxy"

        if not supportsTarget && not supportsProxy then
            None
        elif supportsProxy then
            let defaultKeyParts = keyPartsFromJson context.defaultKey
            let defaultProxyAddress =
                defaultKeyParts
                |> Array.tryHead
                |> Option.defaultValue ""
            let defaultRnAddress =
                if defaultKeyParts.Length > 2 && defaultKeyParts[1] = "proxy-v1" then
                    defaultKeyParts[2]
                else
                    ""
            let defaultTargetKind =
                if defaultKeyParts.Length > 3 && defaultKeyParts[1] = "proxy-v1" then
                    defaultKeyParts[3]
                else
                    "raw"

            let root = element "div" "dynamic-argu-add-key dynamic-argu-proxy-key" null |> setTestId "dynamic-argu-proxy-key"
            let proxyLabel = element "label" "dynamic-argu-label" "Proxy actor address"
            proxyLabel.SetAttribute("for", "dynamic-argu-proxy-actor")
            let proxyActor = input "text" "dynamic-argu-actor-address" "dynamic-argu-proxy-actor"
            proxyActor.SetAttribute("id", "dynamic-argu-proxy-actor")
            proxyActor.SetAttribute("placeholder", "akka.tcp://PtcsHost@127.0.0.1:9779/user/durable-proxy")
            proxyActor.Value <- defaultProxyAddress

            let rnLabel = element "label" "dynamic-argu-label" "RN actor address"
            rnLabel.SetAttribute("for", "dynamic-argu-rn-actor")
            let rnActor = input "text" "dynamic-argu-actor-address" "dynamic-argu-rn-actor"
            rnActor.SetAttribute("id", "dynamic-argu-rn-actor")
            rnActor.SetAttribute("placeholder", "akka.tcp://ResourceNode@127.0.0.1:9791/user/echo")
            rnActor.Value <- defaultRnAddress

            let kindLabel = element "label" "dynamic-argu-label" "Target kind"
            kindLabel.SetAttribute("for", "dynamic-argu-proxy-kind")
            let targetKind = input "text" "dynamic-argu-proxy-kind" "dynamic-argu-proxy-kind"
            targetKind.SetAttribute("id", "dynamic-argu-proxy-kind")
            targetKind.SetAttribute("placeholder", "raw | canvas-json | argu")
            targetKind.Value <- if isBlank defaultTargetKind then "raw" else defaultTargetKind

            let aliasLabel = element "label" "dynamic-argu-label" "Target alias"
            aliasLabel.SetAttribute("for", "dynamic-argu-proxy-alias")
            let aliasInput = input "text" "dynamic-argu-key-alias" "dynamic-argu-proxy-alias"
            aliasInput.SetAttribute("id", "dynamic-argu-proxy-alias")
            aliasInput.SetAttribute("placeholder", "Display name (optional)")

            let actions = element "div" "dynamic-argu-key-actions" null |> setTestId "dynamic-argu-proxy-key-actions"
            let clean = button "dynamic-argu-key-clean" "dynamic-argu-proxy-key-clean" "Clean"
            let cancel = button "dynamic-argu-key-cancel" "dynamic-argu-proxy-key-cancel" "Cancel"
            let submit = button "dynamic-argu-key-ok primary" "dynamic-argu-proxy-key-submit" "OK"
            clean.AddEventListener(
                "click",
                fun () ->
                    proxyActor.Value <- ""
                    rnActor.Value <- ""
                    targetKind.Value <- "raw"
                    aliasInput.Value <- ""
                    proxyActor.Focus())
            cancel.AddEventListener("click", fun () -> context.cancelKey())
            submit.AddEventListener(
                "click",
                fun () ->
                    let proxyAddress = proxyActor.Value.Trim()
                    let rnAddress = rnActor.Value.Trim()
                    let kind = targetKind.Value.Trim()

                    if isBlank proxyAddress then
                        proxyActor.Focus()
                    elif isBlank rnAddress then
                        rnActor.Focus()
                    else
                        let kindValue = if isBlank kind then "raw" else kind
                        let payload: KeySubmitPayloadDto =
                            { keys = [| proxyAddress; "proxy-v1"; rnAddress; kindValue |]
                              displayName = aliasInput.Value.Trim() }

                        context.submitKey(box payload))

            append actions [| clean :> Node; cancel :> Node; submit :> Node |] |> ignore
            append
                root
                [| proxyLabel :> Node
                   proxyActor :> Node
                   rnLabel :> Node
                   rnActor :> Node
                   kindLabel :> Node
                   targetKind :> Node
                   aliasLabel :> Node
                   aliasInput :> Node
                   actions :> Node |]
            |> ignore

            Some(root :> Node)
        else
            let formDocuments = documentKeys ()
            let arguSchemas = schemaKeys ()
            let keys =
                Array.concat [ formDocuments; arguSchemas ]
                |> Array.distinct
                |> Array.sort
            let defaultKeyParts = keyPartsFromJson context.defaultKey
            let defaultProxyAddress =
                defaultKeyParts
                |> Array.tryHead
                |> Option.defaultValue ""
            let defaultTargetAddress =
                if isExplicitTargetKey defaultKeyParts && defaultKeyParts.Length > 2 then
                    defaultKeyParts[2]
                else
                    ""
            let defaultTypeName =
                dynamicTypeNameFromKeyParts defaultKeyParts

            if keys.Length = 0 then
                Some(errorNode "No Dynamic Argu schemas are registered." :> Node)
            else
                let root = element "div" "dynamic-argu-add-key" null |> setTestId "dynamic-argu-add-key"
                let proxyLabel = element "label" "dynamic-argu-label" "Proxy actor address"
                proxyLabel.SetAttribute("for", "dynamic-argu-key-proxy-actor")
                let proxyActor = input "text" "dynamic-argu-actor-address" "dynamic-argu-key-proxy-actor"
                proxyActor.SetAttribute("id", "dynamic-argu-key-proxy-actor")
                proxyActor.SetAttribute("placeholder", "akka.tcp://PtcsHost@127.0.0.1:9779/user/actor-argu-proxy")
                proxyActor.Value <- defaultProxyAddress

                let targetLabel = element "label" "dynamic-argu-label" "Target actor address"
                targetLabel.SetAttribute("for", "dynamic-argu-key-target-actor")
                let targetActor = input "text" "dynamic-argu-actor-address" "dynamic-argu-key-target-actor"
                targetActor.SetAttribute("id", "dynamic-argu-key-target-actor")
                targetActor.SetAttribute("placeholder", "akka.tcp://NativeSystem@127.0.0.1:9453/user/pingpong")
                targetActor.Value <- defaultTargetAddress
                let typeLabel = element "label" "dynamic-argu-label" "DU type or template key"
                typeLabel.SetAttribute("for", "dynamic-argu-key-du-type")
                let typeInput = input "text" "dynamic-argu-du-type" "dynamic-argu-key-du-type"
                typeInput.SetAttribute("id", "dynamic-argu-key-du-type")
                typeInput.SetAttribute("placeholder", "Full DU type name or template key")
                typeInput.Value <- defaultTypeName
                let aliasLabel = element "label" "dynamic-argu-label" "Target alias"
                aliasLabel.SetAttribute("for", "dynamic-argu-key-alias")
                let aliasInput = input "text" "dynamic-argu-key-alias" "dynamic-argu-key-alias"
                aliasInput.SetAttribute("id", "dynamic-argu-key-alias")
                aliasInput.SetAttribute("placeholder", "Display name (optional)")

                let targetConfig = element "div" "dynamic-argu-target-config" null |> setTestId "dynamic-argu-key-target-config"
                let argInput = doc.CreateElement("textarea") :?> HTMLTextAreaElement
                argInput.ClassName <- "dynamic-argu-canonical-arg-string"
                argInput.SetAttribute("rows", "3")
                argInput.SetAttribute("placeholder", "--say \"hello\"")
                setTestId "dynamic-argu-key-canonical-arg-string" argInput |> ignore

                let defaultArgString =
                    dynamicCanonicalArgFromKeyParts defaultKeyParts

                argInput.Value <- defaultArgString

                let renderTargetConfig () =
                    targetConfig.TextContent <- ""
                    let typeName = typeInput.Value.Trim()

                    if isBlank typeName then
                        targetConfig.AppendChild(element "div" "dynamic-argu-target-note" "Enter a full DU type name or registered template key.") |> ignore
                    else
                        match tryFindDocument typeName with
                        | Some _ ->
                            targetConfig.AppendChild(element "div" "dynamic-argu-target-note" "Direct DSL document target; no canonical Argu string required.") |> ignore
                        | None ->
                            let label = element "label" "dynamic-argu-label" "Canonical Argu string"
                            label.SetAttribute("for", "dynamic-argu-key-canonical-arg-string")
                            targetConfig.AppendChild label |> ignore
                            targetConfig.AppendChild argInput |> ignore

                            if Option.isNone (tryFindSchema typeName) then
                                targetConfig.AppendChild(element "div" "dynamic-argu-target-note" "Template keys are validated by the backend resolver.") |> ignore

                typeInput.AddEventListener("input", fun () -> renderTargetConfig ())
                typeInput.AddEventListener("change", fun () -> renderTargetConfig ())

                renderTargetConfig ()

                let actions = element "div" "dynamic-argu-key-actions" null |> setTestId "dynamic-argu-key-actions"
                let clean = button "dynamic-argu-key-clean" "dynamic-argu-key-clean" "Clean"
                let cancel = button "dynamic-argu-key-cancel" "dynamic-argu-key-cancel" "Cancel"
                let submit = button "dynamic-argu-key-ok primary" "dynamic-argu-key-submit" "OK"
                clean.AddEventListener(
                    "click",
                    fun () ->
                        proxyActor.Value <- ""
                        targetActor.Value <- ""
                        typeInput.Value <- ""
                        aliasInput.Value <- ""
                        argInput.Value <- ""
                        renderTargetConfig ()
                        proxyActor.Focus())
                cancel.AddEventListener("click", fun () -> context.cancelKey())
                submit.AddEventListener(
                    "click",
                    fun () ->
                        let proxyAddress = proxyActor.Value.Trim()
                        let targetAddress = targetActor.Value.Trim()
                        let selectedTypeName = typeInput.Value.Trim()
                        let displayName = aliasInput.Value.Trim()
                        let keyTail =
                            match tryFindDocument selectedTypeName with
                            | Some _ -> [||]
                            | None ->
                                let canonicalArgString = argInput.Value.Trim()

                                if isBlank canonicalArgString then
                                    argInput.Focus()
                                    [||]
                                else
                                    [| canonicalArgString |]

                        if isBlank proxyAddress then
                            proxyActor.Focus()
                        elif isBlank targetAddress then
                            targetActor.Focus()
                        elif isBlank selectedTypeName then
                            typeInput.Focus()
                        elif Option.isSome (tryFindDocument selectedTypeName) || keyTail.Length > 0 then
                            let payload: KeySubmitPayloadDto =
                                { keys =
                                    [| yield proxyAddress
                                       yield explicitTargetMarker
                                       yield targetAddress
                                       yield selectedTypeName
                                       yield! keyTail |]
                                  displayName = displayName }

                            context.submitKey(box payload))

                append actions [| clean :> Node; cancel :> Node; submit :> Node |] |> ignore

                append
                    root
                    [| proxyLabel :> Node
                       proxyActor :> Node
                       targetLabel :> Node
                       targetActor :> Node
                       typeLabel :> Node
                       typeInput :> Node
                       aliasLabel :> Node
                       aliasInput :> Node
                       targetConfig :> Node
                       actions :> Node |]
                |> ignore
                Some(root :> Node)

    let unionCaseNamesFromContext (ctx: AppendInputContextDto) (schema: ArguFormSchemaDto) =
        let allowed = arrayOrEmpty ctx.unionCaseNames |> Array.map asText |> Array.filter (not << isBlank)

        if allowed.Length = 0 then
            schema.unionCases |> arrayOrEmpty |> Array.map _.name
        else
            allowed

    let rec flattenNodeDefaults (node: SduiFormNodeDto) =
        seq {
            if not (isNull (box node)) then
                yield node

                for child in arrayOrEmpty node.children do
                    yield! flattenNodeDefaults child

                for item in arrayOrEmpty node.items do
                    yield! flattenNodeDefaults item
        }

    let defaultsFromDocument (document: SduiFormDocumentDto option) : Map<string, string[][]> =
        match document with
        | None -> Map.empty
        | Some document when isNull (box document) -> Map.empty
        | Some document ->
            document.nodes
            |> arrayOrEmpty
            |> Seq.collect flattenNodeDefaults
            |> Seq.choose (fun node ->
                let binding = asText node.binding
                let values = arrayOrEmpty node.defaultValues |> Array.map asText

                if isBlank binding || values.Length = 0 then
                    None
                else
                    Some(binding, values))
            |> Seq.toArray
            |> ArguFormDefaultOccurrences.group

    let defaultValuesReader (defaultMap: Map<string, string[][]>) : string -> string -> string[] =
        ArguFormDefaultOccurrences.reader defaultMap

    let renderField (refresh: unit -> unit) readDefaults caseName (field: ArguFormFieldDto) =
        let row = element "div" "dynamic-argu-field" null |> setTestId ("dynamic-argu-field-" + asText field.name)
        row.SetAttribute("data-dynamic-argu-field", asText field.name)
        row.SetAttribute("data-dynamic-argu-kind", asText field.kind)
        row.AppendChild(label (if isBlank field.label then field.name else field.label)) |> ignore
        let fieldDefaults = readDefaults caseName field.name

        let mutable getter = fun () -> [||]
        let wireInputEvents (node: #Element) =
            node.AddEventListener("input", fun () -> refresh ())
            node.AddEventListener("change", fun () -> refresh ())

        let renderScalarInput testId itemKind options defaults =
            match asText itemKind with
            | "number" ->
                let node = input "number" "dynamic-argu-input" testId
                node.Value <- defaults |> Array.tryHead |> Option.defaultValue ""
                node.SetAttribute("data-dynamic-argu-input", "true")
                wireInputEvents node
                node :> Element, fun () -> [| elementValue node |]
            | "enum" ->
                let node = doc.CreateElement("select") :?> HTMLSelectElement
                node.ClassName <- "dynamic-argu-select"
                setTestId testId node |> ignore
                node.SetAttribute("data-dynamic-argu-input", "true")

                options
                |> arrayOrEmpty
                |> Array.iter (fun value ->
                    let option = doc.CreateElement("option")
                    option.SetAttribute("value", asText value)
                    option.TextContent <- asText value
                    node.AppendChild option |> ignore)

                setElementValue node (defaults |> Array.tryHead |> Option.defaultValue (elementValue node))
                wireInputEvents node
                node :> Element, fun () -> [| elementValue node |]
            | "bool" | "bool-value" ->
                let node = input "checkbox" "dynamic-argu-input" testId
                let value = defaults |> Array.tryHead |> Option.defaultValue ""
                node.Checked <- value.ToLower() = "true" || value = "1" || value.ToLower() = "yes"
                node.SetAttribute("data-dynamic-argu-input", "true")
                wireInputEvents node
                node :> Element, fun () -> [| if node.Checked then "true" else "false" |]
            | _ ->
                let node = input "text" "dynamic-argu-input" testId
                node.Value <- defaults |> Array.tryHead |> Option.defaultValue ""
                node.SetAttribute("data-dynamic-argu-input", "true")
                wireInputEvents node
                node :> Element, fun () -> [| node.Value |]

        match asText field.kind with
        | "number" ->
            let node = input "number" "dynamic-argu-input" ("dynamic-argu-number-" + asText field.name)
            node.Value <- fieldDefaults |> Array.tryHead |> Option.defaultValue ""
            node.SetAttribute("data-dynamic-argu-input", "true")
            wireInputEvents node
            row.AppendChild node |> ignore
            getter <- fun () -> [| elementValue node |]
        | "enum" ->
            let node = doc.CreateElement("select") :?> HTMLSelectElement
            node.ClassName <- "dynamic-argu-select"
            setTestId ("dynamic-argu-enum-" + asText field.name) node |> ignore
            node.SetAttribute("data-dynamic-argu-input", "true")

            field.options
            |> arrayOrEmpty
            |> Array.iter (fun value ->
                let option = doc.CreateElement("option")
                option.SetAttribute("value", asText value)
                option.TextContent <- asText value
                node.AppendChild option |> ignore)

            setElementValue node (fieldDefaults |> Array.tryHead |> Option.defaultValue (elementValue node))
            wireInputEvents node
            row.AppendChild node |> ignore
            getter <- fun () -> [| elementValue node |]
        | "tuple" ->
            let tuple = element "div" "dynamic-argu-tuple" null |> setTestId ("dynamic-argu-tuple-" + asText field.name)
            let itemGetters = ResizeArray<unit -> string[]>()

            field.items
            |> arrayOrEmpty
            |> Array.iteri (fun index item ->
                let itemRow = element "div" "dynamic-argu-tuple-item" null |> setTestId $"dynamic-argu-tuple-item-{asText field.name}-{index + 1}"
                itemRow.AppendChild(label $"{index + 1}. {if isBlank item.label then item.name else item.label}") |> ignore
                let node, valueGetter = renderScalarInput "" item.kind item.options (readDefaults caseName item.name)
                node.SetAttribute("data-dynamic-argu-tuple-item", string (index + 1))
                itemGetters.Add valueGetter
                itemRow.AppendChild node |> ignore
                tuple.AppendChild itemRow |> ignore)

            row.AppendChild tuple |> ignore
            getter <- fun () -> itemGetters |> Seq.collect (fun getter -> getter ()) |> Seq.toArray
        | "list" ->
            let listTestKey = asText caseName + "-" + asText field.name
            let list = element "div" "dynamic-argu-list" null |> setTestId ("dynamic-argu-list-" + listTestKey)
            let add = button "dynamic-argu-add-list-item" ("dynamic-argu-list-add-" + listTestKey) "Add value"

            let addInput defaults =
                let itemRow = element "div" "dynamic-argu-list-item-row" null |> setTestId ("dynamic-argu-list-row-" + listTestKey)
                let node = input "text" "dynamic-argu-input dynamic-argu-list-item-input" ("dynamic-argu-list-item-" + listTestKey)
                node.Value <- defaults |> Array.tryHead |> Option.defaultValue ""
                node.SetAttribute("data-dynamic-argu-input", "true")
                node.SetAttribute("data-dynamic-argu-list-item", "true")
                wireInputEvents node
                let remove = button "dynamic-argu-remove-list-item" ("dynamic-argu-list-remove-" + listTestKey) "Remove"
                remove.AddEventListener("click", fun () ->
                    list.RemoveChild(itemRow) |> ignore
                    refresh ())
                append itemRow [| remove :> Node; node :> Node |] |> ignore
                list.InsertBefore(itemRow, add) |> ignore

            add.AddEventListener("click", fun () ->
                addInput [||]
                refresh ())

            list.AppendChild add |> ignore

            if fieldDefaults.Length = 0 then
                addInput [||]
            else
                fieldDefaults |> Array.iter (fun value -> addInput [| value |])

            row.AppendChild list |> ignore
            getter <-
                fun () ->
                    queryInputs list "input[data-dynamic-argu-list-item='true']"
                    |> Array.map elementValue
        | "bool" | "bool-value" ->
            let node = input "checkbox" "dynamic-argu-input" ("dynamic-argu-bool-" + asText field.name)
            let value = fieldDefaults |> Array.tryHead |> Option.defaultValue ""
            node.Checked <- value.ToLower() = "true" || value = "1" || value.ToLower() = "yes"
            node.SetAttribute("data-dynamic-argu-input", "true")
            wireInputEvents node
            row.AppendChild node |> ignore
            getter <- fun () -> [| if node.Checked then "true" else "false" |]
        | _ ->
            let node = input "text" "dynamic-argu-input" ("dynamic-argu-text-" + asText field.name)
            node.Value <- fieldDefaults |> Array.tryHead |> Option.defaultValue ""
            node.SetAttribute("data-dynamic-argu-input", "true")
            wireInputEvents node
            row.AppendChild node |> ignore
            getter <- fun () -> [| node.Value |]

        row, getter

    let buildRawArgu (unionCase: ArguFormUnionCaseDto) (fieldGetters: (ArguFormFieldDto * (unit -> string[]))[]) =
        let raw =
            fieldGetters
            |> Array.map (fun (field, getter) -> field, getter ())
            |> ClientRawArguCodec.buildRawArguFromValues

        let prefix = (asText unionCase.arguName).Trim()
        let isOptionPrefix = prefix.Length >= 2 && prefix.Substring(0, 2) = "--"

        if isBlank prefix || isOptionPrefix then
            raw
        elif isBlank raw then
            prefix
        else
            prefix + " " + raw

    let renderComposerModeControl (context: AppendInputContextDto) =
        let group = element "div" "append-composer-mode" null |> setTestId "append-composer-mode"
        group.SetAttribute("data-mode", "form")
        let plain = button "append-composer-mode-button" "append-composer-mode-plain" "Plain"
        let formButton = button "append-composer-mode-button" "append-composer-mode-form" "Form"
        plain.SetAttribute("aria-pressed", "false")
        formButton.SetAttribute("aria-pressed", "true")
        plain.AddEventListener("click", fun () -> context.setComposerMode(box "plain"))
        formButton.AddEventListener("click", fun () -> context.setComposerMode(box "form"))
        if context.shape="actor-dynamic" then
            append group [| plain :> Node; formButton :> Node |] |> ignore
        else
            group.AppendChild formButton |> ignore
        group

    let renderSchemaIntoRoot (root: Element) (context: AppendInputContextDto) typeName document (schema: ArguFormSchemaDto) =
        root.TextContent <- ""
        let mutable initializing = true
        let defaultMap = defaultsFromDocument document
        let readDefaults = defaultValuesReader defaultMap
        let isDocumentBacked = Option.isSome document

        let allowed =
            match document with
            | Some _ -> schema.unionCases |> arrayOrEmpty |> Array.map _.name
            | None -> unionCaseNamesFromContext context schema

        let unionCases =
            schema.unionCases
            |> arrayOrEmpty
            |> Array.filter (fun item -> allowed |> Array.exists (fun name -> name = asText item.name))

        root.SetAttribute("data-dynamic-argu-du-type", typeName)
        root.SetAttribute("data-dynamic-form-document-id", match document with | Some document -> asText document.documentId | None -> "")
        root.SetAttribute("data-dynamic-argu-union-cases", String.concat "," allowed)

        if unionCases.Length = 0 then
            root.AppendChild(errorNode ("Dynamic Argu schema has no requested union cases for DU type: " + typeName)) |> ignore
        else
            if not isDocumentBacked then
                root.AppendChild(renderComposerModeControl context) |> ignore

            let fullPreviewOpt =
                if isDocumentBacked then
                    Some(element "pre" "dynamic-argu-raw-preview full" "" |> setTestId "dynamic-argu-raw-preview-full")
                else
                    None

            let fullSendOpt =
                if isDocumentBacked then
                    Some(button "dynamic-argu-send full" "dynamic-argu-send-full" "Send")
                else
                    None

            let fullRaw () =
                let parts = ResizeArray<string>()
                let previews = root.QuerySelectorAll(".dynamic-argu-case-row .dynamic-argu-raw-preview")

                for index in 0 .. previews.Length - 1 do
                    let preview = previews.Item(index)
                    let text = (asText preview.TextContent).Trim()

                    if not (isBlank text) then
                        parts.Add text

                String.Join(" ", parts.ToArray())

            let refreshFullPreview () =
                match fullPreviewOpt with
                | None -> ()
                | Some fullPreview -> fullPreview.TextContent <- fullRaw ()

            unionCases
            |> Array.iter (fun unionCase ->
                let caseName = asText unionCase.name
                let caseRow =
                    element "section" "dynamic-argu-case-row" null
                    |> setTestId ("dynamic-argu-case-" + caseName)

                caseRow.SetAttribute("data-dynamic-argu-case", caseName)

                let headingText = if isBlank unionCase.label then caseName else asText unionCase.label
                let heading = element "div" "dynamic-argu-case-title" headingText |> setTestId ("dynamic-argu-case-title-" + caseName)
                let fields = element "div" "dynamic-argu-fields" null |> setTestId ("dynamic-argu-fields-" + caseName)
                let rawPreview = element "pre" "dynamic-argu-raw-preview" "" |> setTestId ("dynamic-argu-raw-preview-" + caseName)
                let send = button "dynamic-argu-send" ("dynamic-argu-send-" + caseName) "Send"
                let mutable fieldGetters: (ArguFormFieldDto * (unit -> string[]))[] = [||]

                let caseRaw () =
                    buildRawArgu unionCase fieldGetters

                let refreshPreview () =
                    rawPreview.TextContent <- caseRaw ()
                    refreshFullPreview()
                    if not initializing then
                        let payload: AppendSubmitPayloadDto =
                            { rawArgu = if isDocumentBacked then fullRaw () else caseRaw ()
                              duTypeName = typeName
                              unionCaseName = if isDocumentBacked then "__document" else caseName
                              keyJson = context.selectedKeyJson }
                        context.setValue(box payload)

                fieldGetters <-
                    unionCase.fields
                    |> arrayOrEmpty
                    |> Array.map (fun field ->
                        let row, getter = renderField refreshPreview readDefaults caseName field
                        fields.AppendChild row |> ignore
                        field, getter)

                send.AddEventListener(
                    "click",
                    fun () ->
                        let raw = caseRaw ()
                        rawPreview.TextContent <- raw
                        let payload: AppendSubmitPayloadDto =
                            { rawArgu = raw
                              duTypeName = typeName
                              unionCaseName = caseName
                              keyJson = keyJsonForSubmit (normalizeDynamicTargetKeyParts context.keyParts) }

                        context.submit(box payload))

                let children =
                    if isDocumentBacked then
                        [| heading :> Node; fields :> Node; rawPreview :> Node |]
                    else
                        [| heading :> Node; fields :> Node; rawPreview :> Node; send :> Node |]

                append caseRow children |> ignore
                root.AppendChild caseRow |> ignore
                refreshPreview ())

            if isDocumentBacked then
                match fullPreviewOpt, fullSendOpt with
                | Some fullPreview, Some fullSend ->
                    fullSend.AddEventListener(
                        "click",
                        fun () ->
                            let raw = fullRaw ()
                            fullPreview.TextContent <- raw
                            let payload: AppendSubmitPayloadDto =
                                { rawArgu = raw
                                  duTypeName = typeName
                                  unionCaseName = "__document"
                                  keyJson = keyJsonForSubmit (normalizeDynamicTargetKeyParts context.keyParts) }

                            context.submit(box payload))

                    let actions = element "div" "dynamic-argu-composer-actions" null |> setTestId "dynamic-argu-composer-actions"
                    append actions [| renderComposerModeControl context :> Node; fullSend :> Node |] |> ignore
                    append root [| fullPreview :> Node; actions :> Node |] |> ignore
                    refreshFullPreview()
                | _ -> ()

            initializing <- false

    let renderFallbackSchemaWithWarning (root: Element) (context: AppendInputContextDto) typeName message =
        let document = tryFindDocument typeName
        let fallbackContext =
            if isExplicitTargetKey context.keyParts then
                { context with unionCaseNames = [||] }
            else
                context

        let schema =
            match document with
            | Some document when not (isNull (box document.arguFormSchema)) -> Some document.arguFormSchema
            | _ -> tryFindSchema typeName

        match schema with
        | Some schema ->
            renderSchemaIntoRoot root fallbackContext typeName document schema
            let warningText =
                if isBlank message then
                    "Dynamic Argu target resolution failed; FormInput is kept with template defaults."
                else
                    "Dynamic Argu target resolution failed; FormInput is kept with template defaults. " + message

            let warning = errorNode warningText

            if isNull root.FirstChild then
                root.AppendChild warning |> ignore
            else
                root.InsertBefore(warning, root.FirstChild) |> ignore
        | None ->
            root.TextContent <- ""
            root.AppendChild(errorNode (if isBlank message then "Dynamic Argu target resolution failed." else message)) |> ignore

    let renderAppendInput (ctx: obj) =
        let context = ctx |> As<AppendInputContextDto>
        let keyParts = context.keyParts |> normalizeDynamicTargetKeyParts
        let typeName =
            let fromKey = dynamicTypeNameFromKeyParts keyParts

            if isBlank fromKey then
                asText context.duTypeName
            else
                fromKey

        let draft = asText context.valueText
        let resolveKeyParts = resolveKeyPartsFromSelectedKey keyParts |> fun keys -> ArguComposerDraft.resolveKeys keys draft
        let isBackendTarget =
            resolveKeyParts.Length = 3 && not (isBlank resolveKeyParts[2])

        if isBlank typeName || typeName = "proxy-v1" then
            None
        else
            let root = element "div" "dynamic-argu-form" "Loading Dynamic Argu form..." |> setTestId "dynamic-argu-form"
            let showResolutionFailure message =
                // Resolving/validating the authored draft is not permission to
                // remove the registered editing surface. Initialization never
                // publishes defaults back over context.valueText.
                renderFallbackSchemaWithWarning root context typeName
                    (if String.IsNullOrEmpty draft then message
                     else "目前草稿未通過驗證；原文字已保留，表單欄位仍可修正。 " + message)

            if isBackendTarget then
                let request: ResolveTargetRequestDto = { keys = resolveKeyParts }

                postJson<ResolveTargetRequestDto, ResolveTargetReplyDto>
                    "/client-extensions/dynamic/argu/resolve-target"
                    request
                    (fun reply ->
                        if reply.ok && not (isNull (box reply.document)) && not (isNull (box reply.document.arguFormSchema)) then
                            renderSchemaIntoRoot root context (asText reply.templateKey) (Some reply.document) reply.document.arguFormSchema
                        else
                            showResolutionFailure (if isBlank reply.error then "Dynamic Argu target resolution failed." else reply.error))
                    (fun error ->
                        showResolutionFailure error)

                Some(root :> Node)
            else
                let document = tryFindDocument typeName

                let schema =
                    match document with
                    | Some document when not (isNull (box document.arguFormSchema)) -> Some document.arguFormSchema
                    | _ -> tryFindSchema typeName

                match schema with
                | None -> Some(errorNode ("Dynamic Form document or Argu schema not found for target: " + typeName) :> Node)
                | Some schema ->
                    renderSchemaIntoRoot root context typeName document schema
                    Some(root :> Node)

    let registerRenderer name priority renderer =
        let register = JS.Global?PulseTradeRegisterRenderer
        if JS.TypeOf register = JS.Kind.Function then
            JS.Inline("window.PulseTradeRegisterRenderer($0, $1, $2)", name, priority, renderer)

    let registerAppendInputRenderer name priority renderer =
        let register = JS.Global?PulseTradeRegisterAppendInputRenderer
        if JS.TypeOf register = JS.Kind.Function then
            JS.Inline("window.PulseTradeRegisterAppendInputRenderer($0, $1, $2)", name, priority, renderer)

    let registerAddKeyRenderer name priority renderer =
        let register = JS.Global?PulseTradeRegisterAddKeyRenderer
        if JS.TypeOf register = JS.Kind.Function then
            JS.Inline("window.PulseTradeRegisterAddKeyRenderer($0, $1, $2)", name, priority, renderer)

    [<JavaScriptExport>]
    let Register () =
        loadSchemasFromManifest ()
        registerAddKeyRenderer "dynamic-argu-add-key" 100 renderAddKey
        registerAppendInputRenderer "dynamic-argu-append-input" 100 renderAppendInput

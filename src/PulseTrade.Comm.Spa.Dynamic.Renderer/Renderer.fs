namespace PulseTrade.Comm.Spa.Dynamic.Renderer

open System
open PulseTrade.Comm.Spa.Dynamic.Contracts
open WebSharper
open WebSharper.JavaScript
open WebSharper.JavaScript.Dom
open WebSharper.UI
open WebSharper.UI.Html
open WebSharper.UI.Client

type DynamicHostError =
    { Code: string
      Message: string }

type TaRendererCallbacks =
    { SubmitAction: DynamicActionRequest -> Async<Result<DynamicActionResult, DynamicHostError>> }

type TaRendererOptions =
    { MinimumVisibleBars: int
      DefaultVisibleBars: int
      MaximumVisibleBars: int
      EditorSchemas: DynamicTemplateSchema array }

type TaRendererUiState =
    { Window: TaVisibleWindow
      FollowLatest: bool
      HiddenRows: Set<string>
      HiddenTraces: Set<string * string>
      RemovedTraces: Set<string * string>
      AddRowOpen: bool
      CursorIndex: int option
      PendingActionId: string option
      Feedback: string }

type TaPendingBoundaryPan =
    { Direction: PulseTrade.Comm.Spa.Dynamic.Renderer.TaCoverageDirection
      LegacyDelta: int
      IntentTimeline: string array
      IntentWindow: TaVisibleWindow
      TargetStartObservationOrdinal: int64 option
      ObservationCount: int
      QueryGeneration: int64 }

type TaPendingEventRangeSettlement =
    { BaseRowId: string
      StartEventTimeUtc: string
      EndEventTimeExclusiveUtc: string
      ObservationCount: int
      Purpose: TaCoverageWindowPurpose
      QueryGeneration: int64
      ViewportIntentGeneration: int }

type TaPendingQueryViewportSettlement =
    { Query: TaQueryChange
      IntentGeneration: int
      BaselineDataRevision: int64
      BaselineQueryGeneration: int64 }

type TaQueryViewportSettlementDiagnostics =
    { Pending: bool
      Outcome: string
      IntentGeneration: int option
      LatestGeneration: int option
      BaselineDataRevision: int64 option
      BaselineQueryGeneration: int64 option
      CurrentDataRevision: int64 option
      CurrentQueryGeneration: int64 option
      Selection: TaVisibleWindow option
      Applied: TaVisibleWindow option }

[<RequireQualifiedAccess>]
type TaQueuedViewportIntent =
    | LocalRange of SduiAction * string option
    | PreparedCoverage of SduiAction * TaPendingBoundaryPan * string option * string
    | AdjacentCoverage of PulseTrade.Comm.Spa.Dynamic.Renderer.TaCoverageDirection * int
    | NavigatorAdjacentCoverage of PulseTrade.Comm.Spa.Dynamic.Renderer.TaCoverageDirection * int * int * string
    | CoverageWindow of int64 * int * string

type TaRendererDisplayTime =
    { Zone: View<SduiDisplayTimeZone>
      Current: unit -> SduiDisplayTimeZone }

[<JavaScript>]
module TaWorkspaceRenderer =
    // Preparation is bounded computation, not paint. Use the same posted-work
    // primitive as the frame pump so an occluded display cannot stall each batch.
    [<Inline """(function(work){var c=new MessageChannel();c.port1.onmessage=function(){c.port1.close();c.port2.close();work();};c.port2.postMessage(null);})($work)""">]
    let requestBrowserWorkTurn (work: unit -> unit) : unit = X<unit>

    let pendingEventRangeForAction (projection: TaLoadedCoverageProjection option) visibleCount generation action =
        match action with
        | SduiAction.VisibleRangeChanged(_, change) ->
            let pending count purpose queryGeneration =
                Some
                    { BaseRowId = change.BaseRowId
                      StartEventTimeUtc = change.StartEventTimeUtc
                      EndEventTimeExclusiveUtc = change.EndEventTimeExclusiveUtc
                      ObservationCount = count
                      Purpose = purpose
                      QueryGeneration = queryGeneration
                      ViewportIntentGeneration = generation }
            match change.CoverageIntent with
            | Some intent
                when intent.RangeAuthority = TaCoverageRangeAuthority.ExplicitBounds
                     && intent.StartObservationOrdinal.IsNone
                     && intent.Direction.IsNone ->
                pending intent.ObservationCount intent.Purpose intent.QueryGeneration
            | None when visibleCount > 0 ->
                // Plain local pan/zoom has no backend coverage intent, but its
                // selected time anchor still owns presentation while HTTP waits.
                pending visibleCount TaCoverageWindowPurpose.MainPlotPan
                    (projection |> Option.map _.QueryGeneration |> Option.defaultValue 0L)
            | _ -> None
        | _ -> None

    let queuedLocalRangeMatchesDocument coverageIdentity baseRowId queued =
        match queued with
        | Some(TaQueuedViewportIntent.LocalRange(SduiAction.VisibleRangeChanged(_, change), capturedIdentity)) ->
            capturedIdentity = coverageIdentity && baseRowId = Some change.BaseRowId
        | _ -> false

    let pendingCoverageOwnsViewportScope sameAuthorityAndRow boundaryPending queued =
        sameAuthorityAndRow
        && (boundaryPending
            || match queued with
               | Some(TaQueuedViewportIntent.PreparedCoverage _)
               | Some(TaQueuedViewportIntent.CoverageWindow _)
               | Some(TaQueuedViewportIntent.AdjacentCoverage _)
               | Some(TaQueuedViewportIntent.NavigatorAdjacentCoverage _) -> true
               | _ -> false)

    let refreshPreparedCoverageAction capturedIdentity (projection: TaLoadedCoverageProjection option) action (pending: TaPendingBoundaryPan) =
        if capturedIdentity <> (projection |> Option.map _.CoverageIdentity) then None
        else
            match action, projection with
            | SduiAction.VisibleRangeChanged(canvasId, change), Some current ->
                match change.CoverageIntent with
                | Some intent ->
                    let refreshed =
                        { intent with ExpectedCoverageRevision=Some current.CoverageRevision; QueryGeneration=current.QueryGeneration+1L }
                    Some(SduiAction.VisibleRangeChanged(canvasId, {change with CoverageIntent=Some refreshed}),
                         {pending with QueryGeneration=refreshed.QueryGeneration})
                | None -> Some(action, pending)
            | SduiAction.VisibleRangeChanged _, None -> Some(action, pending)
            | _ -> None

    let applyResolvedViewportWindow total window (current: TaRendererUiState) =
        { current with
            Window = window
            FollowLatest = window.StartIndex = RendererModel.viewportMaximumStart total window
            CursorIndex = None }

    let flushViewportIntentNowAndAfterFrame flush scheduleFallback =
        flush ()
        scheduleFallback flush

    let flushViewportIntentAfterActionSettled afterSettled flush scheduleFallback =
        afterSettled ()
        flushViewportIntentNowAndAfterFrame flush scheduleFallback

    let publishWorkSchedulingMetrics prefix (element: Element) (metrics: TaWorkSchedulingMetrics) =
        if not (isNull element) then
            for name, value in
                [| "work-count", string metrics.WorkCount
                   "turn-count", string metrics.TurnCount
                   "work-ms", string metrics.WorkMilliseconds
                   "queue-ms", string metrics.QueueMilliseconds
                   "wall-ms", string metrics.WallMilliseconds
                   "max-turn-ms", string metrics.MaximumTurnMilliseconds
                   "pending-count", string metrics.PendingCount |] do
                element.SetAttribute(prefix + "-" + name, value)

    let axisViewportWidth = Var.Create 1440.0
    let mutable axisResizeBound = false
    let mutable rendererTelemetryInstanceSequence = 0

    type TaPlotPalette =
        { ThemeName: string
          Surface: string
          OverviewSurface: string
          Grid: string
          Cursor: string
          AxisSurface: string
          AxisText: string
          LegendText: string
          Border: string
          OverviewPrice: string
          OverviewCandleUp: string
          OverviewCandleDown: string
          OverviewCandleFlat: string
          OverviewSelection: string
          OverviewBoundary: string
          TooltipSurface: string
          TooltipText: string
          TooltipBorder: string }

    let lightPlotPalette =
        { ThemeName = "light"
          Surface = "#fbfcfe"
          OverviewSurface = "#eef3f8"
          Grid = "#e7ecf3"
          Cursor = "#1f4f73"
          AxisSurface = "#f8fafc"
          AxisText = "#708198"
          LegendText = "#263b55"
          Border = "#c7d3e2"
          OverviewPrice = "#3d718e"
          OverviewCandleUp = "#138a59"
          OverviewCandleDown = "#c53d3d"
          OverviewCandleFlat = "#64748b"
          OverviewSelection = "rgba(203,213,225,.20)"
          OverviewBoundary = "#4ade80"
          TooltipSurface = "#ffffff"
          TooltipText = "#263b55"
          TooltipBorder = "#8ca0b8" }

    let darkPlotPalette =
        { ThemeName = "dark"
          Surface = "#000000"
          OverviewSurface = "#000000"
          Grid = "#334155"
          Cursor = "#7dd3fc"
          AxisSurface = "#0b1017"
          AxisText = "#cbd5e1"
          LegendText = "#e2e8f0"
          Border = "#475569"
          OverviewPrice = "#60a5fa"
          OverviewCandleUp = "#4ade80"
          OverviewCandleDown = "#f87171"
          OverviewCandleFlat = "#94a3b8"
          OverviewSelection = "rgba(203,213,225,.20)"
          OverviewBoundary = "#4ade80"
          TooltipSurface = "#111827"
          TooltipText = "#e2e8f0"
          TooltipBorder = "#64748b" }

    let plotPalette defaultView =
        match (TaPlotSurfacePresentationCodec.resolve defaultView).Theme with
        | TaPlotSurfaceTheme.Dark -> darkPlotPalette
        | TaPlotSurfaceTheme.Light -> lightPlotPalette

    let nextRendererTelemetryInstanceId () =
        rendererTelemetryInstanceSequence <- rendererTelemetryInstanceSequence + 1
        string rendererTelemetryInstanceSequence

    let ensureAxisResizeTracking () =
        if not axisResizeBound then
            axisResizeBound <- true
            let refresh () = axisViewportWidth.Value <- max 320.0 (float JS.Window.InnerWidth - 48.0)
            refresh ()
            JS.Window.AddEventListener("resize", Action<Event>(fun _ -> refresh ()))

    let defaultOptions =
        { MinimumVisibleBars = 12
          DefaultVisibleBars = 48
          MaximumVisibleBars = 4000
          EditorSchemas = [||] }

    let element name attrs (children: seq<#Doc>) =
        Doc.Element name attrs (children |> Seq.cast<Doc>) :> Doc

    let svgElement name attrs children =
        Doc.SvgElement name attrs children :> Doc

    let svgAttr name value = Attr.Create name value

    let fixedText (value: float) =
        string value

    let canvasIdText = function CanvasInstanceId value -> value

    let rowKindText = function
        | TaRowKind.Candlestick -> "Candlestick"
        | TaRowKind.Volume -> "Volume"
        | TaRowKind.Sma -> "SMA"
        | TaRowKind.Dmi -> "DMI"
        | TaRowKind.Adx -> "ADX"
        | TaRowKind.Macd -> "MACD"
        | TaRowKind.HeikinAshi -> "Heikin-Ashi"

    let rowExplicitLabel (row: TaRowSpec) =
        if isNull (box row.Options) then
            None
        else
            match row.Options |> Map.tryFind "label" with
            | Some(SduiValue.Text value) when not (String.IsNullOrWhiteSpace value) -> Some value
            | _ -> None

    let rowDisplayLabel (row: TaRowSpec) =
        rowExplicitLabel row |> Option.defaultValue (rowKindText row.Kind)

    let editorScalarText = function
        | EditorScalarValue.Text value -> value
        | EditorScalarValue.Number value -> fixedText value
        | EditorScalarValue.Bool value -> if value then "true" else "false"

    let editorPathRoot (path: string) =
        let dotIndex = path.IndexOf('.')
        let bracketIndex = path.IndexOf('[')
        [ dotIndex; bracketIndex ]
        |> List.filter (fun index -> index >= 0)
        |> List.sort
        |> List.tryHead
        |> Option.map (fun index -> path.Substring(0, index))
        |> Option.defaultValue path

    let rowEditorSummary schemas (row: TaRowSpec) =
        match TaRowEditorBinding.tryResolve schemas row with
        | Ok(Some(schema, values)) ->
            let details =
                schema.Fields
                |> Array.choose (fun field ->
                    let fieldValues =
                        values
                        |> Array.filter (fun input -> editorPathRoot input.Path = field.Key)
                        |> Array.map (fun input -> editorScalarText input.Value)
                    if fieldValues.Length = 0 then None
                    else Some(field.Label + " " + String.concat ", " fieldValues))
            let parameters = String.concat "; " details
            if String.IsNullOrWhiteSpace parameters then Some schema.DisplayName
            else Some(schema.DisplayName + " · " + parameters)
        | _ -> None

    let rowDisplayLabelWithEditor schemas row =
        match rowExplicitLabel row, rowEditorSummary schemas row with
        | Some label, Some summary -> label + " · " + summary
        | None, Some summary -> summary
        | Some label, None -> label
        | None, None -> rowKindText row.Kind

    let rowTitle (row: TaRowSpec) (traces: TaTraceSpec array) =
        match rowExplicitLabel row with
        | Some label -> label
        | None when isNull traces || traces.Length = 0 -> rowKindText row.Kind
        | None ->
            traces
            |> Array.map (fun trace -> if String.IsNullOrWhiteSpace trace.Label then trace.TraceId else trace.Label)
            |> String.concat " / "
            |> fun value -> if String.IsNullOrWhiteSpace value then rowKindText row.Kind else value

    let normalizeDocumentPresentation (document: TaWorkspaceDocument) =
        let defaultView =
            match TaLoadedCoverageCodec.tryDecode document.DefaultView with
            | Ok(Some projection) ->
                document.DefaultView
                |> TaLoadedCoverageCodec.apply
                    { projection with
                        CoverageRevision = 0L
                        QueryGeneration = 0L }
            | _ -> document.DefaultView

        { document with DefaultView = defaultView }

    let sameDocumentPresentation (left: RuntimeState) (right: RuntimeState) =
        match left.Document, right.Document with
        | None, None -> true
        | Some leftDocument, Some rightDocument ->
            normalizeDocumentPresentation leftDocument = normalizeDocumentPresentation rightDocument
        | _ -> false

    let navigatorDocumentForRenderedFrame cachedDocument (renderedState: RuntimeState) =
        renderedState.Document |> Option.defaultValue cachedDocument

    let navigatorCoverageTelemetryStatus defaultView data =
        let referenceStatus =
            match TaLoadedCoverageCodec.tryDataRef defaultView with
            | Ok None -> "inline"
            | Ok(Some dataRef) ->
                if Map.containsKey dataRef data then "ref-present" else "ref-missing"
            | Error _ -> "ref-invalid"
        let decodeStatus =
            match TaLoadedCoverageCodec.tryDecodeResolved defaultView data with
            | Ok None -> "none"
            | Ok(Some projection) ->
                $"some:{projection.CoverageRevision}:{projection.QueryGeneration}:{projection.ActiveDetail.StartObservationOrdinal}:{projection.ActiveDetail.ObservationCount}"
            | Error errors ->
                match List.tryHead errors with
                | Some error -> $"error:{error.Code}:{error.Field}"
                | None -> "error:unknown"
        referenceStatus + "/" + decodeStatus

    let appendBoundedNavigatorTrace maximumEntries existing entry =
        let previous =
            if String.IsNullOrWhiteSpace existing then
                [||]
            else
                existing.Split([| '|' |], StringSplitOptions.RemoveEmptyEntries)
        let combined = Array.append previous [| entry |]
        let keep = max 1 maximumEntries
        combined
        |> Array.skip (max 0 (combined.Length - keep))
        |> String.concat "|"

    let sameDocumentShell (left: RuntimeState) (right: RuntimeState) =
        left.Identity = right.Identity && sameDocumentPresentation left right

    let chartTopologySignaturePrepared (state: RuntimeState) prepared =
        match state.Document with
        | None -> [||]
        | Some document ->
            document.Rows
            |> Array.collect (fun row ->
                RendererModel.effectiveTraces row
                |> Array.filter _.Visible
                |> Array.map (fun trace ->
                    let timestamps = RendererModel.traceTopologyTimestampsPrepared trace prepared
                    let first = timestamps |> Array.tryHead |> Option.defaultValue ""
                    let last = timestamps |> Array.tryLast |> Option.defaultValue ""
                    row.RowId, trace.TraceId, timestamps.Length, first, last))

    let chartTopologySignature (state: RuntimeState) =
        chartTopologySignaturePrepared state (RendererModel.prepareData state.Data)

    let sameChartTopology (left: RuntimeState) (right: RuntimeState) =
        left.Identity = right.Identity
        && sameDocumentPresentation left right
        && chartTopologySignature left = chartTopologySignature right

    let runtimeDataChanged (left: RuntimeState) (right: RuntimeState) =
        left.Identity <> right.Identity
        || left.DataRevision <> right.DataRevision
        || not (Object.ReferenceEquals(left.Data, right.Data))

    let tryLegendValue readersByRow rowId traceIndex cursorIndex =
        readersByRow
        |> Map.tryFind rowId
        |> Option.bind (Array.tryItem traceIndex)
        |> Option.bind (fun readLegend -> readLegend cursorIndex)

    let tryRowPresentation readersByRow rowId cursorIndex =
        readersByRow
        |> Map.tryFind rowId
        |> Option.bind (fun readers -> readers |> Array.tryPick (fun readValue -> readValue cursorIndex))

    let rec tryReadAtOrBefore readValue index =
        if index < 0 then None
        else
            match readValue index with
            | Some value -> Some value
            | None -> tryReadAtOrBefore readValue (index - 1)

    let tryLegendValueAtOrBefore readersByRow rowId traceIndex cursorIndex =
        readersByRow
        |> Map.tryFind rowId
        |> Option.bind (Array.tryItem traceIndex)
        |> Option.bind (fun readLegend -> tryReadAtOrBefore readLegend cursorIndex)

    let tryRowPresentationAtOrBefore readersByRow rowId cursorIndex =
        readersByRow
        |> Map.tryFind rowId
        |> Option.bind (fun readers -> readers |> Array.tryPick (fun readValue -> tryReadAtOrBefore readValue cursorIndex))

    let tryLatestLegendValue readersByRow rowId traceIndex =
        readersByRow
        |> Map.tryFind rowId
        |> Option.bind (Array.tryItem traceIndex)
        |> Option.bind (fun readLatest -> readLatest ())

    let tryLatestRowPresentation readersByRow rowId =
        readersByRow
        |> Map.tryFind rowId
        |> Option.bind (Array.tryPick (fun readLatest -> readLatest ()))

    let freshnessText (freshness: TaFreshness) =
        match freshness with
        | TaFreshness.Live -> "LIVE"
        | TaFreshness.Delayed lag -> "DELAYED " + fixedText lag.TotalSeconds + "s"
        | TaFreshness.Stale(lag, reason) -> "STALE " + fixedText lag.TotalSeconds + "s / " + reason
        | TaFreshness.Backfill reason -> "BACKFILL / " + reason
        | TaFreshness.Unavailable reason -> "UNAVAILABLE / " + reason

    let freshnessClass (freshness: TaFreshness) =
        match freshness with
        | TaFreshness.Live -> "live"
        | TaFreshness.Delayed _
        | TaFreshness.Backfill _ -> "delayed"
        | TaFreshness.Stale _
        | TaFreshness.Unavailable _ -> "stale"

    let pollText = function
        | RuntimePollState.Unmounted -> "UNMOUNTED"
        | RuntimePollState.MountedIdle -> "MOUNTED"
        | RuntimePollState.Ready -> "READY"
        | RuntimePollState.PollInFlight -> "UPDATING"
        | RuntimePollState.Suspended -> "SUSPENDED"
        | RuntimePollState.PausedForResync -> "RESYNC"
        | RuntimePollState.Backoff _ -> "BACKOFF"
        | RuntimePollState.Disposed -> "DISPOSED"

    let remoteDisabled = function
        | RuntimePollState.PollInFlight
        | RuntimePollState.PausedForResync
        | RuntimePollState.Unmounted
        | RuntimePollState.Disposed -> true
        | _ -> false

    let localViewportDisabled = function
        | RuntimePollState.Unmounted
        | RuntimePollState.Disposed -> true
        | _ -> false

    let resetUiStateForIdentity (current: TaRendererUiState) =
        { current with
            HiddenRows = Set.empty
            HiddenTraces = Set.empty
            RemovedTraces = Set.empty
            CursorIndex = None
            PendingActionId = None
            Feedback = "" }

    let settlePendingActionResult
        requestId
        (result: DynamicActionResult)
        successText
        onAccepted
        onRejected
        afterSettled
        (readUi: unit -> TaRendererUiState)
        (writeUi: TaRendererUiState -> unit) =
        let resultRequestId =
            match result with
            | DynamicActionResult.Accepted(id, _)
            | DynamicActionResult.Rejected(id, _, _)
            | DynamicActionResult.RevisionConflict(id, _) -> id
        let ownsPending = (readUi ()).PendingActionId = Some requestId
        if not ownsPending then ()
        elif resultRequestId <> requestId then
            onRejected ()
            writeUi { (readUi ()) with
                        PendingActionId = None
                        Feedback = "action-correlation-mismatch: result does not match the pending request." }
        else
            match result with
            | DynamicActionResult.Accepted(_, revision) ->
                let feedbackOverride = onAccepted ()
                writeUi { (readUi ()) with
                            PendingActionId = None
                            Feedback = feedbackOverride |> Option.defaultValue (successText + " Revision " + string revision + ".") }
            | DynamicActionResult.Rejected(_, code, message) ->
                onRejected ()
                writeUi { (readUi ()) with PendingActionId = None; Feedback = code + ": " + message }
            | DynamicActionResult.RevisionConflict(_, actualRevision) ->
                onRejected ()
                writeUi { (readUi ()) with
                            PendingActionId = None
                            Feedback = "revision-conflict: workspace is at revision " + string actualRevision + "." }
        // A superseded request must not settle or flush the new workspace's work.
        if ownsPending then afterSettled ()

    let submit
        (callbacks: TaRendererCallbacks)
        (uiState: Var<TaRendererUiState>)
        actualDocumentRevision
        request
        successText
        onAccepted
        onRejected
        afterSettled =
        let expectedRevisionMatches =
            match request.ExpectedDocumentRevision with
            | Some expected -> expected = actualDocumentRevision
            | None -> true

        if uiState.Value.PendingActionId.IsSome then
            uiState.Value <- { uiState.Value with Feedback = "action-in-flight: wait for the pending action result." }
        elif not expectedRevisionMatches then
            onRejected ()
            uiState.Value <-
                { uiState.Value with
                    PendingActionId = None
                    Feedback = "revision-conflict: workspace is at revision " + string actualDocumentRevision + "." }
            afterSettled ()
        else
            uiState.Value <-
                { uiState.Value with
                    PendingActionId = Some request.RequestId
                    Feedback = "Submitting " + request.RequestId + "..." }

            async {
                let! response = callbacks.SubmitAction request
                let result =
                    match response with
                    | Ok accepted -> accepted
                    | Error error -> DynamicActionResult.Rejected(request.RequestId, error.Code, error.Message)

                settlePendingActionResult
                    request.RequestId result successText onAccepted onRejected afterSettled
                    (fun () -> uiState.Value)
                    (fun next -> uiState.Value <- next)
            }
            |> Async.StartImmediate

    let inputText (testId: string) (placeholder: string) (initial: string) (onChanged: string -> unit) =
        element "input" [
            Attr.Create "data-testid" testId
            attr.``type`` "text"
            attr.placeholder placeholder
            attr.value initial
            attr.style "height:30px; min-width:0; width:100%; border:1px solid #b9c6d8; border-radius:4px; background:#fff; color:#142033; padding:4px 7px; box-sizing:border-box; font-size:12px;"
            on.afterRender (fun node ->
                let input = node |> As<HTMLInputElement>
                input.AddEventListener("input", fun () -> onChanged input.Value))
        ] []

    let selectInput (testId: string) (initial: string) (values: (string * string) list) (onChanged: string -> unit) =
        element "select" [
            Attr.Create "data-testid" testId
            attr.style "height:30px; min-width:0; width:100%; border:1px solid #b9c6d8; border-radius:4px; background:#fff; color:#142033; padding:3px 6px; box-sizing:border-box; font-size:12px;"
            on.afterRender (fun node ->
                // WebSharper's DOM wrapper exposes the shared value property through HTMLInputElement.
                let input = node |> As<HTMLInputElement>
                input.Value <- initial
                input.AddEventListener("change", fun () -> onChanged input.Value))
        ] [
            for value, label in values do
                yield element "option" [ attr.value value ] [ text label ]
        ]

    let compactButton (testId: string) (label: string) (titleText: string) (onClick: unit -> unit) =
        button [
            attr.``type`` "button"
            Attr.Create "data-testid" testId
            attr.title titleText
            attr.style "height:30px; border:1px solid #9fb0c6; border-radius:4px; background:#f8fafc; color:#20344f; padding:3px 9px; font-size:12px; cursor:pointer; white-space:nowrap;"
            on.click (fun _ _ -> onClick ())
        ] [ text label ]

    let primaryButtonState (testId: string) (label: string) disabled (onClick: unit -> unit) =
        button [
            attr.``type`` "button"
            Attr.Create "data-testid" testId
            if disabled then attr.disabled "disabled"
            attr.style (if disabled then "height:30px; border:1px solid #9aa8b8; border-radius:4px; background:#d8e0e8; color:#667587; padding:3px 11px; font-size:12px; cursor:not-allowed; white-space:nowrap;" else "height:30px; border:1px solid #0f766e; border-radius:4px; background:#0f766e; color:#fff; padding:3px 11px; font-size:12px; cursor:pointer; white-space:nowrap;")
            on.click (fun _ _ -> if not disabled then onClick ())
        ] [ text label ]

    let primaryButtonView (testId: string) (label: string) (disabled: View<bool>) (isDisabled: unit -> bool) (onClick: unit -> unit) =
        let enabledStyle =
            "height:30px; border:1px solid #0f766e; border-radius:4px; background:#0f766e; color:#fff; padding:3px 11px; font-size:12px; cursor:pointer; white-space:nowrap;"
        let disabledStyle =
            "height:30px; border:1px solid #9aa8b8; border-radius:4px; background:#d8e0e8; color:#667587; padding:3px 11px; font-size:12px; cursor:not-allowed; white-space:nowrap;"

        button [
            attr.``type`` "button"
            Attr.Create "data-testid" testId
            attr.disabledBool disabled
            Attr.Dynamic "style" (disabled |> View.Map (fun value -> if value then disabledStyle else enabledStyle))
            on.click (fun _ _ -> if not (isDisabled ()) then onClick ())
        ] [ text label ]

    let compactRemoteButton (testId: string) (label: string) (titleText: string) (disabled: View<bool>) (isDisabled: unit -> bool) (onClick: unit -> unit) =
        let enabledStyle =
            "height:30px; border:1px solid #9fb0c6; border-radius:4px; background:#f8fafc; color:#20344f; padding:3px 9px; font-size:12px; cursor:pointer; white-space:nowrap;"
        let disabledStyle =
            "height:30px; border:1px solid #c8d2df; border-radius:4px; background:#edf1f5; color:#8b98a8; padding:3px 9px; font-size:12px; cursor:not-allowed; white-space:nowrap;"

        button [
            attr.``type`` "button"
            Attr.Create "data-testid" testId
            attr.title titleText
            attr.disabledBool disabled
            Attr.Dynamic "style" (disabled |> View.Map (fun value -> if value then disabledStyle else enabledStyle))
            on.click (fun _ _ -> if not (isDisabled ()) then onClick ())
        ] [ text label ]

    let primaryButton testId label onClick =
        primaryButtonState testId label false onClick

    let chartFrame titleText metadata legend testId (height: View<int>) children =
        section [
            Attr.Create "data-testid" testId
            Attr.Dynamic "data-row-frame-height" (height |> View.Map string)
            Attr.Dynamic "style" (height |> View.Map (fun value -> "display:flex; flex-direction:column; min-width:0; min-height:" + string value + "px; border-top:1px solid #e1e7ef; background:#fff;"))
        ] [
            div [ attr.style "display:flex; align-items:center; gap:6px 10px; height:28px; min-height:28px; padding:0 8px; color:#40536d; font-size:11px; flex-wrap:nowrap; overflow-x:auto; overflow-y:hidden; white-space:nowrap;" ] [
                strong [ attr.style "margin-right:auto; flex:0 0 auto;" ] [ text titleText ]
                yield! metadata
            ]
            legend
            element "div" [ attr.style "min-width:0; overflow:hidden;" ] children
        ]

    let rowCursorTagStyle leftPercent visible =
        "position:absolute; z-index:3; top:2px; left:" + leftPercent
        + "%; transform:translateX(-50%); box-sizing:border-box; display:grid; grid-template-rows:12px 12px;"
        + " width:92px; min-width:92px; max-width:92px; height:28px; min-height:28px; max-height:28px;"
        + " padding:1px 5px; border:1px solid #9eabba; border-radius:2px; background:#f8fafc; color:#263b55;"
        + " font-family:Consolas,monospace; font-size:10px; font-weight:500; line-height:12px;"
        + " text-align:center; font-variant-numeric:tabular-nums; white-space:nowrap; pointer-events:none;"
        + (if visible then " visibility:visible;" else " visibility:hidden;")

    let rowResizeHandle rowId (bounds: TaRowHeightBounds) (height: Var<int>) =
        let setHeight value = height.Value <- RendererModel.clamp bounds.Minimum bounds.Maximum value
        let resetHeight () = setHeight bounds.DefaultHeight
        let startResize (event: MouseEvent) =
            event.PreventDefault()
            let startClientY = event.ClientY
            let startHeight = height.Value
            let mutable pendingHeight = startHeight
            let mutable framePending = false
            let mutable moveHandler: Action<Event> = null
            let mutable upHandler: Action<Event> = null
            let flush () =
                framePending <- false
                setHeight pendingHeight
            let cleanup () =
                if not (isNull moveHandler) then JS.Document.RemoveEventListener("mousemove", moveHandler)
                if not (isNull upHandler) then JS.Document.RemoveEventListener("mouseup", upHandler)
                if framePending then flush ()
            moveHandler <-
                Action<Event>(fun rawEvent ->
                    let mouse = rawEvent :?> MouseEvent
                    pendingHeight <- startHeight + mouse.ClientY - startClientY
                    if not framePending then
                        framePending <- true
                        JS.RequestAnimationFrame(fun _ -> flush ()) |> ignore)
            upHandler <- Action<Event>(fun _ -> cleanup ())
            JS.Document.AddEventListener("mousemove", moveHandler)
            JS.Document.AddEventListener("mouseup", upHandler)

        button [
            attr.``type`` "button"
            Attr.Create "data-testid" ("ta-row-resize-" + rowId)
            Attr.Create "role" "separator"
            Attr.Create "aria-orientation" "horizontal"
            Attr.Create "aria-label" ("Resize " + rowId + " chart height")
            Attr.Create "aria-valuemin" (string bounds.Minimum)
            Attr.Create "aria-valuemax" (string bounds.Maximum)
            Attr.Dynamic "aria-valuenow" (height.View |> View.Map string)
            attr.title "Drag to resize. Arrow keys resize; Home or double-click resets."
            attr.style "display:block; width:100%; height:8px; min-height:8px; padding:0; border:0; border-top:1px solid #d6e0eb; border-bottom:1px solid #edf1f6; background:#f5f8fb; cursor:ns-resize;"
            on.mouseDown (fun _ event -> startResize event)
            on.click (fun _ event -> if event.Detail >= 2 then resetHeight ())
            on.keyDown (fun _ event ->
                let key = event :?> KeyboardEvent
                let step = if key.ShiftKey then 32 else 8
                match key.Key with
                | "ArrowUp" -> key.PreventDefault(); setHeight (height.Value - step)
                | "ArrowDown" -> key.PreventDefault(); setHeight (height.Value + step)
                | "Home" -> key.PreventDefault(); resetHeight ()
                | _ -> ())
        ] []

    let cursorPosition width pointCount cursorIndex =
        cursorIndex
        |> Option.bind (RendererModel.slotCenter width pointCount)

    let compactTimestamp (value: string) =
        if String.IsNullOrWhiteSpace value then ""
        elif value.Length >= 16 && value[4] = '-' && value[7] = '-' && (value[10] = 'T' || value[10] = ' ') then
            value.Substring(5, 5) + " " + value.Substring(11, 5)
        else
            value

    let timeAxisWithPalette palette (displayTime: TaRendererDisplayTime) testId rowId (timestamps: string array) =
        View.Map2 (fun width zone -> width, zone) axisViewportWidth.View displayTime.Zone
        |> View.Map (fun (width, zone) ->
            // Edge labels are anchored to the plot boundary rather than centered. Reserve
            // one full edge label plus half of its neighbour so compact UTC labels do not overlap.
            let labels = RendererModel.adaptiveTimeLabels 124.0 width timestamps
            div [
                Attr.Create "data-testid" testId
                Attr.Create "data-time-axis-row-id" rowId
                Attr.Create "data-time-axis-tick-count" (string labels.Length)
                Attr.Create "data-display-time-zone" (SduiDisplayTimeZone.id zone)
                Attr.Create "data-plot-surface-theme" palette.ThemeName
                attr.style ("position:relative; min-width:0; height:18px; padding:0 1px; overflow:hidden; background:" + palette.AxisSurface + ";")
            ] [
                for position in 0 .. labels.Length - 1 do
                    let index, label = labels[position]
                    let left = if timestamps.Length <= 1 then 50.0 else float index / float (timestamps.Length - 1) * 100.0
                    let transform = if position = 0 then "none" elif position = labels.Length - 1 then "translateX(-100%)" else "translateX(-50%)"
                    yield
                        span [
                            Attr.Create "data-time-axis-event-time" label
                            Attr.Create "data-canonical-event-time" label
                            Attr.Create "data-display-time-zone" (SduiDisplayTimeZone.id zone)
                            attr.style (
                                "position:absolute; left:" + fixedText left + "%; transform:" + transform
                                + "; max-width:92px; color:" + palette.AxisText + "; font-size:10px; line-height:16px; white-space:nowrap; overflow:hidden; text-overflow:ellipsis;")
                        ] [ text (TaDisplayTimeFormatter.compactOrOriginal zone label) ]
            ] :> Doc)
        |> Doc.EmbedView

    let renderTradingTimeAxisWithPalette palette (displayTime: TaRendererDisplayTime) scaleMinutes boundaryKind isMainPlot testId rowId (plotHeight: View<int>) makeTicks =
        let viewport = View.Map2 (fun width zone -> width, zone) axisViewportWidth.View displayTime.Zone
        View.Map2 (fun (viewportWidth, zone) height ->
            let width = max 1.0 (viewportWidth - if isMainPlot then 136.0 else 0.0)
            let monthly = scaleMinutes > 60.0
            let hourStep, ticks, guides: int * RendererModel.TradingSessionAxisTick array * RendererModel.TradingSessionAxisTick array = makeTicks width zone
            let mutable lastDateX = -1000.0
            // Select opening labels before ordinary hours so a nearby white label cannot
            // hide the session hour. Keep all tick marks even where text cannot fit.
            let selectedHours = ResizeArray<float * string * float>()
            for opening in [ true; false ] do
                for tick in ticks do
                    if not tick.IsMajor && tick.Label <> "" && tick.IsSessionStart = opening then
                        let x = tick.Position * width
                        let spacing = if tick.Label.Contains ":" then 52.0 else 24.0
                        if selectedHours |> Seq.forall (fun (other, _, otherSpacing) -> abs (x - other) >= max spacing otherSpacing) then
                            selectedHours.Add(x, tick.CanonicalUtc, spacing)
            let hourLabels = selectedHours |> Seq.map (fun (_,time,_) -> time) |> Set.ofSeq
            let axis =
                div [
                    Attr.Create "data-testid" testId
                    Attr.Create "data-time-axis-row-id" rowId
                    Attr.Create "data-time-axis-kind" (if isMainPlot then "plot-trading-day" elif monthly then "resident-monthly" else "resident-daily")
                    Attr.Create "data-day-boundary-kind" boundaryKind
                    Attr.Create "data-display-time-zone" (SduiDisplayTimeZone.id zone)
                    Attr.Create "data-hour-step" (string hourStep)
                    attr.style ("position:relative;height:37px;min-height:37px;flex:0 0 37px;overflow:visible;pointer-events:none;"
                                + (if isMainPlot then "margin:0 68px;" else "")
                                + "background:" + palette.AxisSurface + ";color:" + palette.AxisText + ";font:10px Consolas,monospace;")
                ] [
                    for tick in guides do
                        yield span [
                            Attr.Create "data-testid" "ta-plot-four-hour-gridline"
                            Attr.Create "data-canonical-event-time" tick.CanonicalUtc
                            Attr.Create "data-tick-label" tick.Label
                            attr.style ("position:absolute;top:-" + string height + "px;height:" + string height + "px;left:" + fixedText (tick.Position*100.0)
                                        + "%;z-index:1;border-left:1px dashed " + palette.AxisText + ";opacity:0.22;")
                        ] []
                    for tick in ticks do
                        let ratio = tick.Position
                        let left = fixedText (ratio*100.0) + "%"
                        let x = ratio * width
                        let transform = if x<40.0 then "none" elif x>width-40.0 then "translateX(-100%)" else "translateX(-50%)"
                        let color = if tick.IsSessionStart && not tick.IsMajor then "#facc15" elif not tick.IsMajor && not monthly then "#ffffff" else palette.AxisText
                        if not tick.IsMajor then
                            yield span [
                                Attr.Create "data-time-axis-tick" (if monthly then "week" else "hour")
                                Attr.Create "data-canonical-event-time" tick.CanonicalUtc
                                Attr.Create "data-tick-label" tick.Label
                                Attr.Create "data-session-start" (if tick.IsSessionStart then "true" else "false")
                                attr.style ("position:absolute;top:0;left:" + left + ";height:5px;border-left:1px solid " + color + ";")
                            ] []
                        if tick.IsMajor then
                            yield span [
                                Attr.Create "data-testid" (if isMainPlot then "ta-plot-calendar-gridline" else "ta-resident-calendar-gridline")
                                Attr.Create "data-time-axis-tick" (if monthly then "month" else "day")
                                Attr.Create "data-canonical-event-time" tick.CanonicalUtc
                                Attr.Create "data-tick-label" tick.Label
                                attr.style ("position:absolute;top:-" + string height + "px;height:" + string height + "px;left:" + left + ";z-index:1;border-left:1px "
                                            + (if isMainPlot then "dashed " else "solid ") + palette.AxisText + ";opacity:0.35;")
                            ] []
                        if tick.IsMajor && x-lastDateX >= 70.0 then
                            lastDateX <- x
                            yield span [ Attr.Create "data-time-axis-lane" "date"; attr.style ("position:absolute;top:6px;left:" + left + ";transform:" + transform + ";white-space:nowrap;") ] [ text tick.Label ]
                        elif not tick.IsMajor && Set.contains tick.CanonicalUtc hourLabels then
                            yield span [
                                Attr.Create "data-time-axis-lane" (if monthly then "week" else "hour")
                                Attr.Create "data-session-start" (if tick.IsSessionStart then "true" else "false")
                                Attr.Create "data-canonical-event-time" tick.CanonicalUtc
                                attr.style ("position:absolute;top:21px;left:" + left + ";transform:" + transform + ";color:" + color + ";")
                            ] [ text tick.Label ]
                ]
            if isMainPlot then
                div [attr.style ("flex:0 0 37px;min-height:37px;background:"+palette.AxisSurface+";")] [axis] :> Doc
            else axis :> Doc) viewport plotHeight
        |> Doc.EmbedView

    let renderResidentTimeAxisWithPalette palette displayTime scaleMinutes boundaryKind makeTicks =
        renderTradingTimeAxisWithPalette palette displayTime scaleMinutes boundaryKind false "ta-overview-time-axis" "" (View.Const 82)
            (fun _ zone -> 0, (makeTicks zone |> Array.map (fun (tick: RendererModel.ResidentCalendarTick) ->
                { RendererModel.TradingSessionAxisTick.Position = tick.Position; CanonicalUtc = tick.CanonicalUtc
                  Label = tick.Label; IsMajor = tick.IsMajor; IsSessionStart = false })), [||])

    let residentTimeAxisForScaleWithPalette palette displayTime scaleMinutes timestamps =
        renderResidentTimeAxisWithPalette palette displayTime scaleMinutes "calendar"
            (fun zone -> RendererModel.residentCalendarGrid scaleMinutes zone timestamps)

    let residentTimeAxisForTradingDatesWithPalette palette displayTime scaleMinutes timestamps tradingDates =
        renderTradingTimeAxisWithPalette palette displayTime scaleMinutes "trading-date" false "ta-overview-time-axis" "" (View.Const 82)
            (fun _ zone -> 0, RendererModel.tradingSessionAxisGrid false scaleMinutes zone timestamps tradingDates, [||])

    let residentTimeAxisForCoverageWithPalette palette displayTime document prepared projection =
        let scale, makeTicks = RendererModel.residentTimeAxisForCoveragePrepared document prepared projection
        renderTradingTimeAxisWithPalette palette displayTime scale "trading-date" false "ta-overview-time-axis" "" (View.Const 82)
            (fun _ zone -> 0, makeTicks zone, [||])

    let mainTradingTimeAxisWithPalette palette displayTime document row (dataView: View<TaPreparedRendererData>) timestamps plotHeight =
        dataView |> View.Map (fun prepared ->
            let scale = RendererModel.rowCalendarScalePrepared row prepared
            if scale > 60.0 then
                // The 930K/day TA-axis design remains unchanged pending the new demo review.
                timeAxisWithPalette palette displayTime ("ta-time-axis-" + row.RowId) row.RowId timestamps
            else
                let dates = RendererModel.mainTradingDatesForTimelinePrepared document row timestamps prepared
                renderTradingTimeAxisWithPalette palette displayTime scale "trading-date" true ("ta-time-axis-" + row.RowId) row.RowId plotHeight
                    (fun width zone -> RendererModel.mainTradingTimeAxisGrid width scale zone timestamps dates))
        |> Doc.EmbedView

    let residentTimeAxisWithPalette palette displayTime timestamps =
        residentTimeAxisForScaleWithPalette palette displayTime (RendererModel.residentCalendarScale timestamps) timestamps

    let boundaryTimeLabelsWithPreview palette (displayTime: TaRendererDisplayTime) testId rowId captions boundsView (previewView: View<(string * string * string) option>) =
        View.Map3 (fun bounds zone preview ->
            let first, last, approximate = bounds |> Option.defaultValue ("", "", false)
            let label prefix value = (if approximate then "約 " else "") + prefix + (if value = "" then "—" else TaDisplayTimeFormatter.fullOrOriginal zone value)
            let firstText, lastText = label (fst captions) first, label (snd captions) last
            let activePreview = preview |> Option.filter (fun (previewRow, _, _) -> previewRow = rowId)
            let previewStart, previewEnd, startText, endText =
                match activePreview with
                | Some(_, startTime, endTime) ->
                    startTime, endTime,
                    "選取起 " + TaDisplayTimeFormatter.fullOrOriginal zone startTime,
                    "選取迄 " + TaDisplayTimeFormatter.fullOrOriginal zone endTime
                | None -> "", "", firstText, lastText
            div [
                Attr.Create "data-testid" testId
                Attr.Create "data-ta-main-boundary-row" rowId
                Attr.Create "data-canonical-start" first
                Attr.Create "data-canonical-end" last
                Attr.Create "data-preview" (if activePreview.IsSome then "true" else "false")
                Attr.Create "data-preview-start" previewStart
                Attr.Create "data-preview-end" previewEnd
                Attr.Create "data-time-approximate" (if approximate then "true" else "false")
                Attr.Create "data-default-start-text" firstText
                Attr.Create "data-default-end-text" lastText
                attr.style ("display:flex; flex:1 1 460px; justify-content:space-between; align-items:center; flex-wrap:wrap; gap:2px 12px; min-width:0; min-height:18px; padding:0 4px; font-family:Consolas,monospace; font-size:10px; color:" + palette.AxisText + "; background:" + palette.AxisSurface + ";")
            ] [
                span [Attr.Create "data-time-boundary-start" "true"; attr.style "white-space:nowrap;"] [text startText]
                span [Attr.Create "data-time-boundary-end" "true"; attr.style "white-space:nowrap;"] [text endText]
            ] :> Doc) boundsView displayTime.Zone previewView
        |> Doc.EmbedView

    let boundaryTimeLabelsWithApproximation palette displayTime testId rowId captions boundsView =
        boundaryTimeLabelsWithPreview palette displayTime testId rowId captions boundsView (View.Const None)

    let boundaryTimeLabels palette displayTime testId rowId boundsView =
        boundaryTimeLabelsWithApproximation palette displayTime testId rowId ("首根 ","末根 ")
            (boundsView |> View.Map (Option.map (fun (first,last) -> first,last,false)))

    let timeAxis testId rowId timestamps =
        let zone = Var.Create SduiDisplayTimeZone.Utc
        timeAxisWithPalette lightPlotPalette { Zone = zone.View; Current = fun () -> zone.Value } testId rowId timestamps

    let globalCalendarAxisWithPalette palette testId rowId (anchors: TaOverviewAnchor array) =
        axisViewportWidth.View
        |> View.Map (fun width ->
            let ticks = RendererModel.globalCalendarTicks 24.0 width anchors
            let laneCount = if ticks.Length = 0 then 1 else (ticks |> Array.maxBy _.Lane).Lane + 1
            let axisHeight = laneCount * 15 + 7
            div [
                Attr.Create "data-testid" testId
                Attr.Create "data-time-axis-row-id" rowId
                Attr.Create "data-time-axis-tick-count" (string ticks.Length)
                Attr.Create "data-time-axis-kind" "global-calendar"
                Attr.Create "data-global-calendar-lane-count" (string laneCount)
                Attr.Create "data-plot-surface-theme" palette.ThemeName
                attr.style ("position:relative; min-width:0; height:" + string axisHeight + "px; padding:0 1px; overflow:hidden; background:" + palette.AxisSurface + ";")
            ] [
                for tick in ticks do
                    let left = if anchors.Length <= 1 then 50.0 else float tick.AnchorIndex / float (anchors.Length - 1) * 100.0
                    let x = left * width / 100.0
                    let transform = if x < 40.0 then "none" elif x > width - 40.0 then "translateX(-100%)" else "translateX(-50%)"
                    let kind = if tick.IsYearBoundary then "year" else "quarter"
                    let lane = string tick.Lane
                    let top = string (tick.Lane * 15 + 5) + "px"
                    yield span [
                        Attr.Create "data-time-axis-tick" kind
                        Attr.Create "data-canonical-event-time" tick.EventTimeUtc
                        attr.style ("position:absolute;top:0;left:" + fixedText left + "%;height:5px;border-left:1px solid " + palette.AxisText + ";")
                    ] []
                    yield
                        span [
                            Attr.Create "data-time-axis-event-time" tick.EventTimeUtc
                            Attr.Create "data-canonical-event-time" tick.EventTimeUtc
                            Attr.Create "data-global-calendar-tick-kind" kind
                            Attr.Create "data-global-calendar-tick-lane" lane
                            attr.style (
                                "position:absolute; top:" + top + "; left:" + fixedText left + "%; transform:" + transform
                                + "; color:" + palette.AxisText + "; font:10px Consolas,monospace; line-height:14px; white-space:nowrap;")
                        ] [ text tick.Label ]
            ] :> Doc)
        |> Doc.EmbedView

    let rectanglePath x y width height =
        "M " + fixedText x + " " + fixedText y
        + " h " + fixedText width
        + " v " + fixedText height
        + " h " + fixedText (-width)
        + " Z"

    let attachResidentOverviewSticky background (getScope: unit -> Element) (slot: Element) =
        let content = slot.QuerySelector("[data-testid='ta-overview-with-axis']")
        if not (isNull content) then
            let originalStyle = content.GetAttribute("style")
            let contentStyle = (content |> As<HTMLElement>).Style
            let slotStyle = (slot |> As<HTMLElement>).Style
            let mutable stopped = false
            let mutable framePending = false
            let mutable lastLayout: (float * float * float * float) option = None
            let mutable observer: MutationObserver option = None

            let refresh () =
                if not stopped && slot.IsConnected then
                    let scope = getScope ()
                    let bounds = slot.GetBoundingClientRect()
                    let computed = JS.Window.GetComputedStyle(slot)
                    let insetText = computed.GetPropertyValue("--ptcs-resident-overview-top").Trim().Replace("px", "")
                    let inset =
                        match Double.TryParse insetText with
                        | true, value -> max 0.0 value
                        | _ -> 0.0
                    let height = content.GetBoundingClientRect().Height
                    let layout =
                        if isNull scope || not scope.IsConnected || bounds.Width <= 0.0
                           || computed.GetPropertyValue("visibility") = "hidden"
                           || computed.GetPropertyValue("display") = "none" then None
                        else
                            RendererModel.stickyOverviewTop inset bounds.Bottom (scope.GetBoundingClientRect().Bottom) height
                            |> Option.map (fun top -> top, bounds.Left, bounds.Width, height)
                    if layout <> lastLayout then
                        match layout with
                        | Some(top, left, width, height) ->
                            slotStyle.SetProperty("height", fixedText height + "px")
                            contentStyle.SetProperty("position", "fixed")
                            contentStyle.SetProperty("top", fixedText top + "px")
                            contentStyle.SetProperty("left", fixedText left + "px")
                            contentStyle.SetProperty("width", fixedText width + "px")
                            contentStyle.SetProperty("z-index", "30")
                            contentStyle.SetProperty("background", background)
                            slot.SetAttribute("data-overview-sticky", "true")
                            slot.SetAttribute("data-overview-sticky-top", fixedText top)
                        | None ->
                            slotStyle.SetProperty("height", "")
                            content.SetAttribute("style", if isNull originalStyle then "" else originalStyle)
                            slot.SetAttribute("data-overview-sticky", "false")
                            slot.RemoveAttribute("data-overview-sticky-top")
                        lastLayout <- layout

            let schedule () =
                if not stopped && not framePending then
                    framePending <- true
                    JS.RequestAnimationFrame(fun _ ->
                        framePending <- false
                        refresh ()) |> ignore
            let scrollHandler = Action<Event>(fun _ -> schedule ())
            let resizeHandler = Action<Event>(fun _ -> schedule ())
            let dispose () =
                if not stopped then
                    stopped <- true
                    JS.Window.RemoveEventListener("scroll", scrollHandler, true)
                    JS.Window.RemoveEventListener("resize", resizeHandler)
                    observer |> Option.iter (fun value -> value.Disconnect())
                    observer <- None
            let lifetime =
                MutationObserver(Action<MutationRecord array, MutationObserver>(fun _ _ ->
                    if slot.IsConnected then schedule () else dispose ()))
            observer <- Some lifetime
            let observed = MutationObserverInit()
            observed.ChildList <- true
            observed.Attributes <- true
            observed.AttributeFilter <- [| "style"; "class"; "hidden" |]
            // Observe only the ancestor chain: removal/visibility changes wake us,
            // while streaming row/text mutations do not create a body-subtree observer.
            let mutable ancestor = slot.ParentNode
            while not (isNull ancestor) do
                lifetime.Observe(ancestor, observed)
                ancestor <- ancestor.ParentNode
            JS.Window.AddEventListener("scroll", scrollHandler, true)
            JS.Window.AddEventListener("resize", resizeHandler)
            schedule ()

    let selectionBoundaryTimeLabels palette (displayTime:TaRendererDisplayTime) selectionWindow boundsView =
        View.Map3 (fun (left,right) bounds zone ->
            match bounds with
            | None -> Doc.Empty
            | Some(first,last) ->
                let anchor ratio = fixedText (100.0*max 0.0 (min 1.0 ratio))+"%"
                let label testId ratio top caption value =
                    let position=anchor ratio
                    let formatted=caption+TaDisplayTimeFormatter.fullOrOriginal zone value
                    span [
                        Attr.Create "data-testid" testId
                        Attr.Create "data-canonical-time" value
                        Attr.Create "data-anchor-ratio" (fixedText ratio)
                        attr.title formatted
                        attr.style ("position:absolute; top:"+top+"px; left:clamp(0px,calc("+position+" - 97px),max(0px,calc(100% - 194px))); width:194px; max-width:100%; box-sizing:border-box; padding:0 3px; overflow:hidden; text-overflow:ellipsis; white-space:nowrap; border:1px solid "+palette.OverviewBoundary+"; border-radius:2px; color:"+palette.TooltipText+"; background:"+palette.TooltipSurface+";")
                    ] [text formatted]
                div [
                    Attr.Create "data-testid" "ta-resident-visible-boundary-times"
                    attr.style ("position:relative; height:38px; min-width:0; pointer-events:none; font-family:Consolas,monospace; font-size:10px; line-height:16px; background:"+palette.AxisSurface+";")
                ] [
                    span [Attr.Create "data-testid" "ta-resident-visible-start-anchor"; attr.style ("position:absolute; top:0; height:18px; left:"+anchor left+"; border-left:1px solid "+palette.OverviewBoundary+";")] []
                    span [Attr.Create "data-testid" "ta-resident-visible-end-anchor"; attr.style ("position:absolute; top:18px; height:18px; left:"+anchor right+"; border-left:1px solid "+palette.OverviewBoundary+";")] []
                    label "ta-resident-visible-start" left "0" "可視起 " first
                    label "ta-resident-visible-end" right "18" "可視迄 " last
                ] :> Doc) selectionWindow boundsView displayTime.Zone
        |> Doc.EmbedView

    let overviewSvgWithPaletteAndEventTime palette (formatEventTime: View<string -> string>) (points: TaOverviewCandlePoint array) (stripeVisuals: TaOverviewStripeVisual array) referenceLength selectionWindow onReady onPointerDown onDragEnd =
        let width = 1000.0
        let height = 82.0
        let stripeTooltip = Var.Create<Option<float * TaOverviewStripeVisual array>>(None)
        let sampled = RendererModel.compactOverviewCandles 280 points
        let authoredWickCount =
            sampled
            |> Array.sumBy (fun point -> if point.High.IsSome && point.Low.IsSome then 1 else 0)
        let bodyOnlyCount = sampled.Length - authoredWickCount
        let low, high =
            sampled
            |> Array.collect (fun point ->
                let bodyLow = min point.Open point.Close
                let bodyHigh = max point.Open point.Close
                [| point.Low |> Option.defaultValue bodyLow
                   point.High |> Option.defaultValue bodyHigh |])
            |> RendererModel.paddedRange 0.0 1.0
        let candleSlot = if sampled.Length = 0 then width else width / float sampled.Length
        let candleBodyWidth = max 1.0 (min 3.2 (candleSlot * 0.58))
        let xAt index = candleSlot * (float index + 0.5)
        let yAt value = RendererModel.normalize low high 8.0 62.0 value
        let wickPath =
            sampled
            |> Array.mapi (fun index point -> index, point)
            |> Array.choose (fun (index, point) ->
                match point.High, point.Low with
                | Some pointHigh, Some pointLow ->
                    let x = fixedText (xAt index)
                    Some("M " + x + " " + fixedText (yAt pointHigh) + " L " + x + " " + fixedText (yAt pointLow))
                | _ -> None)
            |> String.concat " "
        let bodyPath keep =
            sampled
            |> Array.mapi (fun index point -> index, point)
            |> Array.filter (snd >> keep)
            |> Array.map (fun (index, point) ->
                let openY = yAt point.Open
                let closeY = yAt point.Close
                rectanglePath
                    (xAt index - candleBodyWidth / 2.0)
                    (min openY closeY)
                    candleBodyWidth
                    (max 0.8 (abs (closeY - openY))))
            |> String.concat " "
        let upBodyPath = bodyPath (fun point -> point.Close > point.Open)
        let downBodyPath = bodyPath (fun point -> point.Close < point.Open)
        let flatBodyPath = bodyPath (fun point -> point.Close = point.Open)
        let selectionGeometry ratios = RendererModel.navigatorSelectionBounds width ratios
        let geometryText projection = selectionWindow |> View.Map (selectionGeometry >> projection >> fixedText)
        let selectionX = geometryText fst
        let selectionWidth = geometryText snd
        let selectionRightX = geometryText (fun (selectionX, selectionWidth) -> selectionX + selectionWidth)
        let handleGeometry selection =
            let selectionX, selectionWidth = selection
            RendererModel.navigatorResizeHandleGeometry width selectionX selectionWidth
        let leftHandleX = geometryText (handleGeometry >> fun (left, _, _) -> left)
        let rightHandleX = geometryText (handleGeometry >> fun (_, right, _) -> right)
        let handleWidth = geometryText (handleGeometry >> fun (_, _, hitWidth) -> hitWidth)
        let mutable latestSelectionRatios = 0.0, 0.0
        let observedSelectionWindow =
            selectionWindow
            |> View.Map (fun ratios ->
                latestSelectionRatios <- ratios
                ratios)
        let leftRatioText = observedSelectionWindow |> View.Map (fst >> fixedText)
        let rightRatioText = observedSelectionWindow |> View.Map (snd >> fixedText)
        let leftVisualStyle =
            selectionWindow
            |> View.Map (fun ratios ->
                let selectionX, _ = selectionGeometry ratios
                if selectionX <= 0.0001 then "transform:translateX(1px);" else "")
        let rightVisualStyle =
            selectionWindow
            |> View.Map (fun ratios ->
                let selectionX, selectionWidth = selectionGeometry ratios
                if selectionX + selectionWidth >= width - 0.0001 then "transform:translateX(-1px);" else "")
        let stripeX visual =
            RendererModel.slotCenter width referenceLength visual.SlotIndex
            |> Option.defaultValue (width / 2.0)
            |> fun value -> max 0.0 (min width (value + float visual.Lane * 1.5))
        let stripePaths =
            stripeVisuals
            |> Array.groupBy (fun visual ->
                let first = visual.Stripes[0]
                first.Color, first.StrokeWidthCssPixels)
            |> Array.map (fun ((color, strokeWidth), visuals) ->
                let path =
                    visuals
                    |> Array.map (fun visual ->
                        let x = stripeX visual |> fixedText
                        "M " + x + " 0 L " + x + " 82")
                    |> String.concat " "
                color, strokeWidth, visuals |> Array.sumBy (fun visual -> visual.Stripes.Length), path)
        let stripeBuckets =
            stripeVisuals
            |> Array.groupBy (stripeX >> Math.Round >> int)
            |> Map.ofArray
        svgElement "svg" [
            Attr.Create "data-testid" "ta-overview-navigator"
            Attr.Create "data-plot-surface-theme" palette.ThemeName
            Attr.Create "data-loaded-sample-count" (string sampled.Length)
            Attr.Create "data-overview-source-count" (string points.Length)
            Attr.Create "data-drag-hit-target-css-pixels" "24"
            Attr.Dynamic "data-selection-left-ratio" leftRatioText
            Attr.Dynamic "data-selection-right-ratio" rightRatioText
            svgAttr "viewBox" "0 0 1000 82"
            svgAttr "preserveAspectRatio" "none"
            attr.style ("display:block; width:100%; height:82px; min-width:0; background:" + palette.OverviewSurface + "; border:1px solid " + palette.Border + "; border-radius:4px; box-sizing:border-box; touch-action:none; cursor:default;")
            on.afterRender onReady
            Attr.Create "data-drag-event-binding" "navigator-root"
            Attr.Create "data-drag-bounds-source" "navigator-root"
            Attr.Handler "pointerdown" (fun element event -> onPointerDown (element |> As<Element>) event)
            Attr.Handler "pointerup" (fun _ event -> onDragEnd event)
            on.mouseMove (fun element event ->
                let bounds = element.GetBoundingClientRect()
                let interactionSurface = element.QuerySelector("[data-testid='ta-overview-interaction-surface']")
                let trackBounds =
                    if isNull interactionSurface then bounds
                    else interactionSurface.GetBoundingClientRect()
                let trackWidth = trackBounds.Width
                let trackLeft = trackBounds.Left
                if trackWidth > 0.0 then
                    let html = element |> As<HTMLElement>
                    let dragOutcome = element.GetAttribute("data-drag-outcome")
                    if dragOutcome = "tracking" || dragOutcome = "moving" then
                        html.Style.SetProperty("cursor", "grabbing")
                    else
                        let pointerX = float event.ClientX - trackLeft
                        let cursor =
                            match RendererModel.navigatorDragMode trackWidth 24.0 latestSelectionRatios pointerX with
                            | Some TaWindowDrag.Move -> "grab"
                            | Some _ -> "ew-resize"
                            | None -> "default"
                        html.Style.SetProperty("cursor", cursor)
                    let x = max 0.0 (min width ((float event.ClientX - trackLeft) / trackWidth * width))
                    let pixel = int (Math.Round x)
                    let candidates =
                        [| pixel; pixel - 1; pixel + 1; pixel - 2; pixel + 2 |]
                        |> Array.tryPick (fun key -> Map.tryFind key stripeBuckets)
                    stripeTooltip.Value <- candidates |> Option.map (fun values -> x, values))
            on.mouseLeave (fun element _ ->
                stripeTooltip.Value <- None
                let dragOutcome = element.GetAttribute("data-drag-outcome")
                if dragOutcome <> "tracking" && dragOutcome <> "moving" then
                    (element |> As<HTMLElement>).Style.SetProperty("cursor", "default"))
        ] [
            yield svgElement "rect" [
                Attr.Create "data-testid" "ta-overview-interaction-surface"
                Attr.Create "data-drag-event-binding" "bubbles-to-navigator-root"
                Attr.Create "data-drag-bounds-source" "navigator-root"
                svgAttr "x" "0"; svgAttr "y" "0"; svgAttr "width" "1000"; svgAttr "height" "82"
                svgAttr "fill" "transparent"; svgAttr "pointer-events" "all"
            ] []
            yield svgElement "path" [
                Attr.Create "data-testid" "ta-overview-candle-wicks"
                Attr.Create "data-candle-sample-count" (string sampled.Length)
                Attr.Create "data-authored-wick-count" (string authoredWickCount)
                Attr.Create "data-body-only-count" (string bodyOnlyCount)
                svgAttr "d" wickPath
                svgAttr "fill" "none"
                svgAttr "stroke" palette.OverviewPrice
                svgAttr "stroke-width" "0.8"
                svgAttr "vector-effect" "non-scaling-stroke"
                svgAttr "pointer-events" "none"
            ] []
            yield svgElement "path" [
                Attr.Create "data-testid" "ta-overview-candle-up-bodies"
                svgAttr "d" upBodyPath
                svgAttr "fill" palette.OverviewCandleUp
                svgAttr "stroke" "none"
                svgAttr "pointer-events" "none"
            ] []
            yield svgElement "path" [
                Attr.Create "data-testid" "ta-overview-candle-down-bodies"
                svgAttr "d" downBodyPath
                svgAttr "fill" palette.OverviewCandleDown
                svgAttr "stroke" "none"
                svgAttr "pointer-events" "none"
            ] []
            yield svgElement "path" [
                Attr.Create "data-testid" "ta-overview-candle-flat-bodies"
                svgAttr "d" flatBodyPath
                svgAttr "fill" palette.OverviewCandleFlat
                svgAttr "stroke" "none"
                svgAttr "pointer-events" "none"
            ] []
            for color, strokeWidth, stripeCount, path in stripePaths do
                yield
                    svgElement "path" [
                        Attr.Create "data-testid" "ta-overview-stripe-path"
                        Attr.Create "data-stripe-count" (string stripeCount)
                        svgAttr "d" path
                        svgAttr "fill" "none"
                        svgAttr "stroke" color
                        svgAttr "stroke-width" (fixedText strokeWidth)
                        svgAttr "vector-effect" "non-scaling-stroke"
                        svgAttr "pointer-events" "none"
                    ] []
            yield svgElement "rect" [
                Attr.Create "data-testid" "ta-overview-selection"
                Attr.Dynamic "x" selectionX; svgAttr "y" "1"; Attr.Dynamic "width" selectionWidth; svgAttr "height" "80"
                svgAttr "fill" palette.OverviewSelection; svgAttr "stroke" "none"; svgAttr "pointer-events" "none"
            ] []
            yield svgElement "rect" [
                Attr.Create "data-testid" "ta-overview-move-hit"
                Attr.Create "data-window-drag-mode" TaWindowDrag.Move
                Attr.Dynamic "x" selectionX; svgAttr "y" "0"; Attr.Dynamic "width" selectionWidth; svgAttr "height" "82"
                svgAttr "fill" "transparent"; svgAttr "pointer-events" "all"; svgAttr "style" "cursor:grab;"
            ] []
            yield svgElement "line" [
                Attr.Create "data-testid" "ta-overview-left-handle-visual"
                Attr.Create "data-stroke-width-css-pixels" "2"
                Attr.Dynamic "style" leftVisualStyle
                Attr.Dynamic "x1" selectionX; Attr.Dynamic "x2" selectionX
                svgAttr "y1" "1"; svgAttr "y2" "81"
                svgAttr "stroke" palette.OverviewBoundary; svgAttr "stroke-width" "2"
                svgAttr "vector-effect" "non-scaling-stroke"; svgAttr "pointer-events" "none"
            ] []
            yield svgElement "rect" [
                Attr.Create "data-testid" "ta-overview-left-handle"
                Attr.Create "data-window-drag-mode" TaWindowDrag.ResizeLeft
                Attr.Dynamic "x" leftHandleX; svgAttr "y" "0"; Attr.Dynamic "width" handleWidth; svgAttr "height" "82"
                svgAttr "fill" "transparent"; svgAttr "pointer-events" "all"; svgAttr "style" "cursor:ew-resize;"
            ] []
            yield svgElement "line" [
                Attr.Create "data-testid" "ta-overview-right-handle-visual"
                Attr.Create "data-stroke-width-css-pixels" "2"
                Attr.Dynamic "style" rightVisualStyle
                Attr.Dynamic "x1" selectionRightX; Attr.Dynamic "x2" selectionRightX
                svgAttr "y1" "1"; svgAttr "y2" "81"
                svgAttr "stroke" palette.OverviewBoundary; svgAttr "stroke-width" "2"
                svgAttr "vector-effect" "non-scaling-stroke"; svgAttr "pointer-events" "none"
            ] []
            yield svgElement "rect" [
                Attr.Create "data-testid" "ta-overview-right-handle"
                Attr.Create "data-window-drag-mode" TaWindowDrag.ResizeRight
                Attr.Dynamic "x" rightHandleX; svgAttr "y" "0"; Attr.Dynamic "width" handleWidth; svgAttr "height" "82"
                svgAttr "fill" "transparent"; svgAttr "pointer-events" "all"; svgAttr "style" "cursor:ew-resize;"
            ] []
            yield
                View.Map2 (fun formatTime tooltip ->
                    match tooltip with
                    | None -> Doc.Empty
                    | Some(x, visuals) ->
                        let value = RendererModel.overviewStripeHoverTextWith formatTime visuals
                        let bounded = if value.Length <= 180 then value else value.Substring(0, 177) + "..."
                        let boxX = max 4.0 (min 716.0 (x + 6.0))
                        svgElement "g" [ Attr.Create "data-testid" "ta-overview-stripe-tooltip"; svgAttr "pointer-events" "none" ] [
                            svgElement "rect" [ svgAttr "x" (fixedText boxX); svgAttr "y" "3"; svgAttr "width" "280"; svgAttr "height" "18"; svgAttr "rx" "2"; svgAttr "fill" palette.TooltipSurface; svgAttr "fill-opacity" "0.95"; svgAttr "stroke" palette.TooltipBorder; svgAttr "stroke-width" "0.7" ] []
                            svgElement "text" [ svgAttr "x" (fixedText (boxX + 5.0)); svgAttr "y" "15"; svgAttr "fill" palette.TooltipText; svgAttr "font-family" "Consolas,monospace"; svgAttr "font-size" "9" ] [ text bounded ]
                        ] :> Doc)
                    formatEventTime stripeTooltip.View
                |> Doc.EmbedView
        ]

    let overviewSvgWithPalette palette points stripeVisuals referenceLength selectionWindow onReady onPointerDown onDragEnd =
        overviewSvgWithPaletteAndEventTime palette (View.Const id) points stripeVisuals referenceLength selectionWindow onReady onPointerDown onDragEnd

    let overviewSvg points stripeVisuals referenceLength selectionWindow onReady onPointerDown onDragEnd =
        overviewSvgWithPalette lightPlotPalette points stripeVisuals referenceLength selectionWindow onReady onPointerDown onDragEnd

    let globalOverviewSvgWithPalette palette (points: TaOverviewCandlePoint array) selectionWindow onReady onPointerDown onDragEnd =
        let width = 1000.0
        let height = 58.0
        let sampled = RendererModel.compactOverviewCandles 280 points
        let low, high =
            sampled
            |> Array.collect (fun point ->
                let bodyLow = min point.Open point.Close
                let bodyHigh = max point.Open point.Close
                [| point.Low |> Option.defaultValue bodyLow
                   point.High |> Option.defaultValue bodyHigh |])
            |> RendererModel.paddedRange 0.0 1.0
        let xAt index =
            if sampled.Length <= 1 then width / 2.0
            else float index / float (sampled.Length - 1) * width
        let yAt value = RendererModel.normalize low high 6.0 50.0 value
        let pricePath =
            sampled
            |> Array.mapi (fun index point ->
                (if index = 0 then "M " else "L ")
                + fixedText (xAt index)
                + " "
                + fixedText (yAt point.Close))
            |> String.concat " "
        let renderedTrackWidth = Var.Create width
        let semanticGeometry _ ratios = RendererModel.navigatorSelectionBounds width ratios
        let visualGeometry renderedWidth ratios = RendererModel.navigatorMinimumCssSelectionBounds width renderedWidth 12.0 ratios
        let hitGeometry renderedWidth ratios = RendererModel.navigatorMinimumCssSelectionBounds width renderedWidth 16.0 ratios
        let geometryText geometry projection =
            View.Map2
                (fun ratios renderedWidth -> geometry renderedWidth ratios |> projection |> fixedText)
                selectionWindow
                renderedTrackWidth.View
        let semanticSelectionX = geometryText semanticGeometry fst
        let semanticSelectionWidth = geometryText semanticGeometry snd
        let selectionX = geometryText visualGeometry fst
        let selectionWidth = geometryText visualGeometry snd
        let moveHitX = geometryText hitGeometry fst
        let moveHitWidth = geometryText hitGeometry snd
        let mutable latestSelectionRatios = 0.0, 0.0
        let observedSelectionWindow =
            selectionWindow
            |> View.Map (fun ratios ->
                latestSelectionRatios <- ratios
                ratios)
        let leftRatioText = observedSelectionWindow |> View.Map (fst >> fixedText)
        let rightRatioText = observedSelectionWindow |> View.Map (snd >> fixedText)

        svgElement "svg" [
            Attr.Create "data-testid" "ta-global-overview-navigator"
            Attr.Create "data-plot-surface-theme" palette.ThemeName
            Attr.Create "data-global-source-count" (string points.Length)
            Attr.Dynamic "data-selection-left-ratio" leftRatioText
            Attr.Dynamic "data-selection-right-ratio" rightRatioText
            svgAttr "viewBox" "0 0 1000 58"
            svgAttr "preserveAspectRatio" "none"
            attr.style ("display:block; width:100%; height:58px; min-width:0; background:" + palette.OverviewSurface + "; border:1px solid " + palette.Border + "; border-radius:4px; box-sizing:border-box; touch-action:none; cursor:default;")
            on.afterRender (fun element ->
                let bounds = element.GetBoundingClientRect()
                if bounds.Width > 0.0 then renderedTrackWidth.Value <- bounds.Width
                onReady element)
            Attr.Handler "pointerdown" (fun element event -> onPointerDown (element |> As<Element>) event)
            Attr.Handler "pointerup" (fun _ event -> onDragEnd event)
            on.mouseMove (fun element event ->
                let bounds = element.GetBoundingClientRect()
                if bounds.Width > 0.0 then
                    let pointerRatio = (float event.ClientX - bounds.Left) / bounds.Width
                    let left, right = latestSelectionRatios
                    let outcome = element.GetAttribute("data-drag-outcome")
                    let cursor =
                        if outcome = "tracking" || outcome = "moving" then "grabbing"
                        elif pointerRatio >= left && pointerRatio <= right then "grab"
                        else "default"
                    (element |> As<HTMLElement>).Style.SetProperty("cursor", cursor))
            on.mouseLeave (fun element _ ->
                let outcome = element.GetAttribute("data-drag-outcome")
                if outcome <> "tracking" && outcome <> "moving" then
                    (element |> As<HTMLElement>).Style.SetProperty("cursor", "default"))
        ] [
            svgElement "rect" [
                Attr.Create "data-testid" "ta-global-overview-interaction-surface"
                svgAttr "x" "0"; svgAttr "y" "0"; svgAttr "width" "1000"; svgAttr "height" (fixedText height)
                svgAttr "fill" "transparent"; svgAttr "pointer-events" "all"
            ] []
            svgElement "path" [
                Attr.Create "data-testid" "ta-global-overview-price"
                svgAttr "d" pricePath
                svgAttr "fill" "none"
                svgAttr "stroke" palette.OverviewPrice
                svgAttr "stroke-width" "1"
                svgAttr "vector-effect" "non-scaling-stroke"
                svgAttr "pointer-events" "none"
            ] []
            svgElement "rect" [
                Attr.Create "data-testid" "ta-global-overview-selection"
                Attr.Dynamic "data-semantic-x" semanticSelectionX
                Attr.Dynamic "data-semantic-width" semanticSelectionWidth
                Attr.Dynamic "x" selectionX; svgAttr "y" "1"; Attr.Dynamic "width" selectionWidth; svgAttr "height" "56"
                svgAttr "fill" palette.OverviewSelection; svgAttr "stroke" palette.OverviewBoundary; svgAttr "stroke-width" "1"
                svgAttr "vector-effect" "non-scaling-stroke"; svgAttr "pointer-events" "none"
            ] []
            svgElement "rect" [
                Attr.Create "data-testid" "ta-global-overview-move-hit"
                Attr.Create "data-window-drag-mode" TaWindowDrag.Move
                Attr.Dynamic "data-semantic-x" semanticSelectionX
                Attr.Dynamic "data-semantic-width" semanticSelectionWidth
                Attr.Dynamic "x" moveHitX; svgAttr "y" "0"; Attr.Dynamic "width" moveHitWidth; svgAttr "height" "58"
                svgAttr "fill" "transparent"; svgAttr "pointer-events" "all"; svgAttr "style" "cursor:grab;"
            ] []
        ]

    let candleSvg testId (points: TaCandlePoint array) cursorIndex =
        let width = 1000.0
        let height = 250.0
        let top = 12.0
        let plotHeight = 214.0
        let lows = points |> Array.map _.Low
        let highs = points |> Array.map _.High
        let low, high = RendererModel.paddedRange 0.0 1.0 (Array.append lows highs)
        let slot = if points.Length = 0 then width else width / float points.Length
        let bodyWidth = max 2.0 (slot * 0.56)

        svgElement "svg" [
            svgAttr "viewBox" "0 0 1000 250"
            svgAttr "preserveAspectRatio" "none"
            svgAttr "role" "img"
            svgAttr "aria-label" "Candlestick chart"
            Attr.Create "data-testid" testId
            attr.style "display:block; width:100%; height:250px; background:#fbfcfe;"
        ] [
            for gridIndex in 0 .. 4 do
                let y = top + plotHeight * float gridIndex / 4.0
                yield svgElement "line" [ svgAttr "x1" "0"; svgAttr "x2" "1000"; svgAttr "y1" (fixedText y); svgAttr "y2" (fixedText y); svgAttr "stroke" "#e7ecf3"; svgAttr "stroke-width" "1" ] []

            for index in 0 .. points.Length - 1 do
                let point = points[index]
                let x = slot * (float index + 0.5)
                let openY = RendererModel.normalize low high top plotHeight point.Open
                let closeY = RendererModel.normalize low high top plotHeight point.Close
                let highY = RendererModel.normalize low high top plotHeight point.High
                let lowY = RendererModel.normalize low high top plotHeight point.Low
                let rising = point.Close >= point.Open
                let color = if rising then "#0f8a78" else "#c2414b"
                let bodyY = min openY closeY
                let bodyHeight = max 1.2 (abs (closeY - openY))
                yield svgElement "line" [ svgAttr "x1" (fixedText x); svgAttr "x2" (fixedText x); svgAttr "y1" (fixedText highY); svgAttr "y2" (fixedText lowY); svgAttr "stroke" color; svgAttr "stroke-width" "1.4" ] []
                yield svgElement "rect" [ svgAttr "x" (fixedText (x - bodyWidth / 2.0)); svgAttr "y" (fixedText bodyY); svgAttr "width" (fixedText bodyWidth); svgAttr "height" (fixedText bodyHeight); svgAttr "fill" color; svgAttr "rx" "0.6" ] []

            match cursorPosition width points.Length cursorIndex with
            | Some x ->
                yield svgElement "line" [ Attr.Create "data-testid" (testId + "-crosshair"); svgAttr "x1" (fixedText x); svgAttr "x2" (fixedText x); svgAttr "y1" "0"; svgAttr "y2" "226"; svgAttr "stroke" "#1f4f73"; svgAttr "stroke-width" "1"; svgAttr "stroke-dasharray" "3 3" ] []
            | None -> ()

        ]

    let lineSvg testId color (points: TaLinePoint array) cursorIndex =
        let width = 1000.0
        let height = 112.0
        let top = 10.0
        let plotHeight = 82.0
        let low, high = points |> Array.map _.Value |> RendererModel.paddedRange 0.0 1.0
        let step = if points.Length <= 1 then width else width / float (points.Length - 1)
        let path =
            points
            |> Array.mapi (fun index point ->
                let command = if index = 0 then "M" else "L"
                command + " " + fixedText (float index * step) + " " + fixedText (RendererModel.normalize low high top plotHeight point.Value))
            |> String.concat " "

        svgElement "svg" [
            svgAttr "viewBox" "0 0 1000 112"
            svgAttr "preserveAspectRatio" "none"
            Attr.Create "data-testid" testId
            attr.style "display:block; width:100%; height:112px; background:#fbfcfe;"
        ] [
            yield svgElement "line" [ svgAttr "x1" "0"; svgAttr "x2" "1000"; svgAttr "y1" "51"; svgAttr "y2" "51"; svgAttr "stroke" "#e7ecf3"; svgAttr "stroke-width" "1" ] []
            yield svgElement "path" [ svgAttr "d" path; svgAttr "fill" "none"; svgAttr "stroke" color; svgAttr "stroke-width" "2"; svgAttr "stroke-linejoin" "round"; svgAttr "stroke-linecap" "round"; svgAttr "vector-effect" "non-scaling-stroke" ] []
            match cursorPosition width points.Length cursorIndex with
            | Some x -> yield svgElement "line" [ Attr.Create "data-testid" (testId + "-crosshair"); svgAttr "x1" (fixedText x); svgAttr "x2" (fixedText x); svgAttr "y1" "0"; svgAttr "y2" "92"; svgAttr "stroke" "#1f4f73"; svgAttr "stroke-width" "1"; svgAttr "stroke-dasharray" "3 3" ] []
            | None -> ()
        ]

    let volumeSvg (points: TaCandlePoint array) cursorIndex =
        let width = 1000.0
        let height = 100.0
        let maximum = points |> Array.map _.Volume |> Array.fold max 1.0
        let slot = if points.Length = 0 then width else width / float points.Length

        svgElement "svg" [
            svgAttr "viewBox" "0 0 1000 100"
            svgAttr "preserveAspectRatio" "none"
            Attr.Create "data-testid" "ta-volume-svg"
            attr.style "display:block; width:100%; height:100px; background:#fbfcfe;"
        ] [
            for index in 0 .. points.Length - 1 do
                let point = points[index]
                let barHeight = max 1.0 (point.Volume / maximum * 86.0)
                let color = if point.Close >= point.Open then "#6bb5a9" else "#d4868d"
                yield svgElement "rect" [ svgAttr "x" (fixedText (slot * float index + slot * 0.18)); svgAttr "y" (fixedText (94.0 - barHeight)); svgAttr "width" (fixedText (max 1.0 (slot * 0.64))); svgAttr "height" (fixedText barHeight); svgAttr "fill" color ] []

            match cursorPosition width points.Length cursorIndex with
            | Some x -> yield svgElement "line" [ Attr.Create "data-testid" "ta-volume-crosshair"; svgAttr "x1" (fixedText x); svgAttr "x2" (fixedText x); svgAttr "y1" "0"; svgAttr "y2" "100"; svgAttr "stroke" "#1f4f73"; svgAttr "stroke-width" "1"; svgAttr "stroke-dasharray" "3 3" ] []
            | None -> ()
        ]

    let compositeSvgReactivePreparedLiveWithGuides (guideTool: Var<TaChartGuideTool option>) (guides: Var<TaChartGuide list>) priceTickSize yBounds palette (displayTime: TaRendererDisplayTime) rowId isBaseRow (traces: TaTraceSpec array) preparedData (dataView: View<TaPreparedRendererData>) (fullTimeline: string array) (referenceTimestamps: string array) (cursorIndex: View<int option>) setCursorIndex commitCursorIndex (chartPixelHeight: Var<int>) scheduleValueRefresh (mainPlotInteractionMode: View<TaMainPlotInteractionMode>) currentMainPlotInteractionMode onMainPlotPointerDown onMainPlotContextMenu consumeMainPlotClickSuppression onPointActivated =
        let width = 1000.0
        let hasCandles = traces |> Array.exists (fun trace -> trace.Kind = TaTraceKind.Candlestick)
        let height = if hasCandles then 250.0 else 112.0
        let top = if hasCandles then 0.0 else 10.0
        let plotHeight = if hasCandles then height else 92.0
        let color = RendererModel.traceColor
        let pointerMode =
            View.Map2 (fun tool mode -> if Option.isSome tool then TaMainPlotInteractionMode.Cursor else mode) guideTool.View mainPlotInteractionMode

        let xAt index =
            RendererModel.slotCenter width referenceTimestamps.Length index
            |> Option.defaultValue (width / 2.0)

        let maximumVisualPoints = 1000
        let referenceSlots = RendererModel.referenceSlotsByTimestamp referenceTimestamps
        let hasCandleOption key (trace: TaTraceSpec) = Map.tryFind key trace.Options = Some(SduiValue.Bool true)
        let usesCandleSpan trace = hasCandleOption "pairedFormingCandle" trace || hasCandleOption "nativeCandleEnvelope" trace

        let compactLinePoints (values: (int * TaLinePoint) array) =
            RendererModel.compactProjectedLinePoints maximumVisualPoints referenceTimestamps.Length values

        let prepareGeometry currentPixelHeight currentData =
            let sourcePresentationTimestamps (trace: TaTraceSpec) =
                let dataRef =
                    match trace.CandleDataRefs with
                    | Some refs -> refs.OpenRef
                    | None -> trace.DataRef
                let isUnavailable point =
                    match trace.Kind with
                    | TaTraceKind.Candlestick
                    | TaTraceKind.Volume -> RendererModel.parseCandleResolved point.Temporal point.Payload |> Option.isNone
                    | TaTraceKind.Line
                    | TaTraceKind.Histogram -> RendererModel.parseLineResolved point.Temporal point.Payload |> Option.isNone
                    | TaTraceKind.Marker
                    | TaTraceKind.OverviewStripe -> false
                RendererModel.projectedLastSourceTimestampWhere isUnavailable referenceTimestamps dataRef currentData

            let preparedTraces: (int * TaTraceSpec * TaCandlePoint array * TaLinePoint array) array =
                traces
                |> Array.mapi (fun traceIndex trace ->
                    match trace.Kind with
                    | TaTraceKind.Candlestick
                    | TaTraceKind.Volume ->
                        let candles = RendererModel.candleSeriesForTracePrepared trace currentData
                        traceIndex, trace, candles, [||]
                    | TaTraceKind.Line
                    | TaTraceKind.Histogram ->
                        let lines = RendererModel.lineSeriesPrepared trace.DataRef currentData
                        traceIndex, trace, [||], lines
                    | TaTraceKind.Marker
                    | TaTraceKind.OverviewStripe ->
                        traceIndex, trace, [||], [||])

            let candleTargets = System.Collections.Generic.Dictionary<string, System.Collections.Generic.Dictionary<string, TaCandlePoint>>()
            for _, trace, candles, _ in preparedTraces do
                if trace.Kind = TaTraceKind.Candlestick then
                    candleTargets[trace.TraceId] <- RendererModel.candlePointsByTimestamp candles

            let ordinaryCandleSeries =
                if referenceTimestamps.Length <= maximumVisualPoints then
                    let projected = ResizeArray<int * TaTraceSpec * int * int * TaCandlePoint>()
                    for traceIndex, trace, candles, _ in preparedTraces do
                        if trace.Kind = TaTraceKind.Candlestick && not (usesCandleSpan trace) then
                            for point in candles do
                                match RendererModel.candleSlotRange referenceTimestamps point with
                                | Some(first, lastExclusive) ->
                                    let sourceSpanCount = lastExclusive - first
                                    for slotIndex in first .. lastExclusive - 1 do
                                        projected.Add(traceIndex, trace, slotIndex, sourceSpanCount, point)
                                | None -> ()
                    projected.ToArray()
                else
                    // Keep the full coarse-candle projection semantics without allocating one
                    // tuple per repeated base slot and then grouping/sorting those tuples.
                    let projectionKinds = 2
                    let bucketCount = maximumVisualPoints
                    let accumulatorCount = traces.Length * projectionKinds * bucketCount
                    let firstSlots = Array.create accumulatorCount Int32.MaxValue
                    let lastSlots = Array.create accumulatorCount -1
                    let sourceSpans = Array.zeroCreate<int> accumulatorCount
                    let opens = Array.zeroCreate<float> accumulatorCount
                    let highs = Array.zeroCreate<float> accumulatorCount
                    let lows = Array.zeroCreate<float> accumulatorCount
                    let closes = Array.zeroCreate<float> accumulatorCount
                    let volumes = Array.zeroCreate<float> accumulatorCount
                    let lastPoints: TaCandlePoint option array = Array.create accumulatorCount None

                    let accumulatorIndex traceIndex projected bucketIndex =
                        ((traceIndex * projectionKinds + projected) * bucketCount) + bucketIndex

                    for traceIndex, trace, candles, _ in preparedTraces do
                        if trace.Kind = TaTraceKind.Candlestick && not (usesCandleSpan trace) then
                            for point in candles do
                                match RendererModel.candleSlotRange referenceTimestamps point with
                                | Some(first, lastExclusive) ->
                                    let sourceSpanCount = lastExclusive - first
                                    let projected = if sourceSpanCount > 1 then 1 else 0
                                    for slotIndex in first .. lastExclusive - 1 do
                                        let bucketIndex = min (bucketCount - 1) (slotIndex * bucketCount / referenceTimestamps.Length)
                                        let index = accumulatorIndex traceIndex projected bucketIndex
                                        if slotIndex < firstSlots[index] then
                                            firstSlots[index] <- slotIndex
                                            opens[index] <- point.Open
                                        if slotIndex >= lastSlots[index] then
                                            lastSlots[index] <- slotIndex
                                            closes[index] <- point.Close
                                            lastPoints[index] <- Some point
                                        if sourceSpans[index] = 0 then
                                            highs[index] <- point.High
                                            lows[index] <- point.Low
                                        else
                                            highs[index] <- max highs[index] point.High
                                            lows[index] <- min lows[index] point.Low
                                        sourceSpans[index] <- max sourceSpans[index] sourceSpanCount
                                        volumes[index] <- volumes[index] + point.Volume
                                | None -> ()

                    [| for traceIndex in 0 .. traces.Length - 1 do
                           for projected in 0 .. projectionKinds - 1 do
                               for bucketIndex in 0 .. bucketCount - 1 do
                                   let index = accumulatorIndex traceIndex projected bucketIndex
                                   match lastPoints[index] with
                                   | Some lastPoint ->
                                       let aggregate =
                                           { lastPoint with
                                               Open = opens[index]
                                               High = highs[index]
                                               Low = lows[index]
                                               Close = closes[index]
                                               Volume = volumes[index] }
                                       yield
                                           traceIndex,
                                           traces[traceIndex],
                                           (firstSlots[index] + lastSlots[index]) / 2,
                                           sourceSpans[index],
                                           aggregate
                                   | None -> () |]

            let candleSeries =
                let paired =
                    [| for traceIndex, trace, candles, _ in preparedTraces do
                           if trace.Kind = TaTraceKind.Candlestick && usesCandleSpan trace then
                               for point in candles do
                                   match RendererModel.candleSpanInVisibleWindow fullTimeline referenceTimestamps point with
                                   | Some(first, lastExclusive) ->
                                       yield traceIndex, trace, first, lastExclusive - first, point
                                   | None -> () |]
                Array.append ordinaryCandleSeries paired

            let projectedLinePoints =
                preparedTraces
                |> Array.map (fun (index, trace, candles, lines) ->
                    let points =
                        (match trace.Kind with
                         | TaTraceKind.Volume ->
                             candles
                             |> Array.map (fun point -> { Timestamp = point.Timestamp; Value = point.Volume; Temporal = point.Temporal })
                         | TaTraceKind.Line
                         | TaTraceKind.Histogram -> lines
                         | _ -> [||])
                        |> RendererModel.projectedLinePoints referenceTimestamps
                    index, trace, points)

            let linePoints =
                projectedLinePoints
                |> Array.map (fun (index, trace, points) -> index, trace, compactLinePoints points)

            let markerPlacements =
                preparedTraces
                |> Array.collect (fun (_, trace, _, _) ->
                    if trace.Kind <> TaTraceKind.Marker then
                        [||]
                    else
                        match TaMarkerTraceOptionsCodec.tryDecode trace.Options with
                        | None -> [||]
                        | Some options ->
                            traces
                            |> Array.tryFind (fun candidate -> candidate.TraceId = options.TargetTraceId && candidate.Kind = TaTraceKind.Candlestick)
                            |> Option.bind (fun target ->
                                match candleTargets.TryGetValue target.TraceId with
                                | true, targetByTimestamp ->
                                    Some(
                                        RendererModel.markerPlacementsPreparedWithIndexes
                                            trace
                                            target.TraceId
                                            targetByTimestamp
                                            currentData
                                            referenceSlots)
                                | _ -> None)
                            |> Option.defaultValue [||])
                |> RendererModel.assignAggregateMarkerLanes

            let overviewStripePlacements =
                preparedTraces
                |> Array.collect (fun (_, trace, _, _) ->
                    if trace.Kind = TaTraceKind.OverviewStripe then
                        RendererModel.overviewStripePlacementsPrepared trace currentData referenceTimestamps
                    else
                        [||])

            let mutable hasScaleValue = false
            let mutable scaleLow = 0.0
            let mutable scaleHigh = 0.0
            let includeScaleValue value =
                if hasScaleValue then
                    scaleLow <- min scaleLow value
                    scaleHigh <- max scaleHigh value
                else
                    hasScaleValue <- true
                    scaleLow <- value
                    scaleHigh <- value

            for _, _, _, _, point in candleSeries do
                includeScaleValue point.Low
                includeScaleValue point.High

            for _, trace, points in projectedLinePoints do
                if trace.Kind = TaTraceKind.Histogram then
                    includeScaleValue 0.0
                for _, point in points do
                    includeScaleValue point.Value

            let bounds =
                if not hasScaleValue then
                    None
                else
                    Some(scaleLow, scaleHigh)
            let low, high =
                if hasCandles then
                    RendererModel.paddedBoundsForCssPixels
                        0.0
                        1.0
                        height
                        plotHeight
                        (float currentPixelHeight)
                        15.0
                        bounds
                elif not hasScaleValue then
                    0.0, 1.0
                elif scaleLow = scaleHigh then
                    scaleLow - 1.0, scaleHigh + 1.0
                else
                    let padding = max ((scaleHigh - scaleLow) * 0.08) 0.0001
                    scaleLow - padding, scaleHigh + padding
            let low, high = RendererModel.constrainYAxis yBounds (low, high)
            let readers =
                preparedTraces
                |> Array.map (fun (traceIndex, trace, candles, _) ->
                    let label = if String.IsNullOrWhiteSpace trace.Label then trace.TraceId else trace.Label
                    let sourceTimestamps = sourcePresentationTimestamps trace
                    let unavailablePresentation index =
                        sourceTimestamps
                        |> Array.tryItem index
                        |> Option.flatten
                        |> Option.map (fun timestamp -> { Timestamp = timestamp; Value = "Unavailable" })
                    match trace.Kind with
                    | TaTraceKind.Candlestick
                    | TaTraceKind.Volume ->
                        let values =
                            RendererModel.projectedCandleCursorValues isBaseRow referenceTimestamps candles
                        let cursorReader index =
                            values
                            |> Array.tryItem index
                            |> Option.flatten
                            |> Option.map (RendererModel.candleCursorPointValue label trace.Kind)
                        let legendReader index =
                            values
                            |> Array.tryItem index
                            |> Option.flatten
                            |> Option.map (fun point ->
                                { Timestamp = point.Timestamp
                                  Value =
                                    if trace.Kind = TaTraceKind.Volume then fixedText point.Volume
                                    else
                                        "O " + fixedText point.Open
                                        + " H " + fixedText point.High
                                        + " L " + fixedText point.Low
                                        + " C " + fixedText point.Close
                                        + " V " + fixedText point.Volume })
                            |> Option.orElseWith (fun () -> unavailablePresentation index)
                        let latestLegend = tryReadAtOrBefore legendReader (referenceTimestamps.Length - 1)
                        cursorReader, legendReader, latestLegend
                    | TaTraceKind.Line
                    | TaTraceKind.Histogram ->
                        let values: TaLinePoint option array = Array.create referenceTimestamps.Length None
                        projectedLinePoints
                        |> Array.tryFind (fun (index, _, _) -> index = traceIndex)
                        |> Option.iter (fun (_, _, points) ->
                            for index, point in points do
                                if index >= 0 && index < values.Length then
                                    values[index] <- Some point)
                        let cursorReader index =
                            values
                            |> Array.tryItem index
                            |> Option.flatten
                            |> Option.map (RendererModel.lineCursorPointValue label)
                        let legendReader index =
                            values
                            |> Array.tryItem index
                            |> Option.flatten
                            |> Option.map (fun point -> { Timestamp = point.Timestamp; Value = fixedText point.Value })
                            |> Option.orElseWith (fun () -> unavailablePresentation index)
                        let latestLegend = tryReadAtOrBefore legendReader (referenceTimestamps.Length - 1)
                        cursorReader, legendReader, latestLegend
                    | TaTraceKind.Marker
                    | TaTraceKind.OverviewStripe ->
                        (fun _ -> None), (fun _ -> None), None)
            let cursorReaders = readers |> Array.map (fun (cursorReader, _, _) -> cursorReader)
            let legendReaders = readers |> Array.map (fun (_, legendReader, _) -> legendReader)
            let latestLegendValues = readers |> Array.map (fun (_, _, latestLegend) -> latestLegend)

            preparedTraces, candleSeries, linePoints, markerPlacements, overviewStripePlacements, cursorReaders, legendReaders, latestLegendValues, low, high

        let initialGeometry = prepareGeometry chartPixelHeight.Value preparedData
        let mutable latestPointGeometry = initialGeometry
        let _, initialCandleSeries, initialLinePoints, initialMarkerPlacements, initialOverviewStripePlacements, initialCursorReaders, initialLegendReaders, initialLatestLegendValues, initialLow, initialHigh = initialGeometry
        let markerVisualState = Var.Create(initialMarkerPlacements, initialOverviewStripePlacements, initialLow, initialHigh)
        let yAxisTicks =
            markerVisualState.View
            |> View.Map (fun (_, _, low, high) ->
                let ticks =
                    match priceTickSize with
                    | Some tickSize -> RendererModel.priceYAxisTickValues tickSize low high
                    | None -> RendererModel.yAxisTickValues 5 low high
                RendererModel.yAxisTickGeometry low high top plotHeight height ticks)
        let readerStates =
            Array.map3
                (fun cursorReader legendReader latestLegend -> ref (cursorReader, legendReader, latestLegend))
                initialCursorReaders
                initialLegendReaders
                initialLatestLegendValues

        let slot = if referenceTimestamps.Length = 0 then width else width / float referenceTimestamps.Length
        let svgTestId = if hasCandles then "ta-candle-" + rowId else "ta-composite-" + rowId

        let candlePaths traceIndex (_, currentCandles, _, _, _, _, _, _, low, high) =
            let buckets = Array.init 8 (fun _ -> ResizeArray<string>())
            for currentTraceIndex, trace, slotIndex, sourceSpanCount, (point: TaCandlePoint) in currentCandles do
                if currentTraceIndex = traceIndex then
                    let projectedOffset = if sourceSpanCount > 1 then 4 else 0
                    let directionOffset = if point.Close >= point.Open then 0 else 2
                    let wickIndex = projectedOffset + directionOffset
                    let center =
                        if usesCandleSpan trace then slot * (float slotIndex + float sourceSpanCount / 2.0)
                        else xAt slotIndex
                    let bodyWidth =
                        let span = if usesCandleSpan trace then float sourceSpanCount else 1.0
                        let proportion = if hasCandleOption "nativeCandleEnvelope" trace && sourceSpanCount > 1 then 0.90 else 0.64
                        max 2.0 (slot * span * proportion)
                    let highY = RendererModel.normalize low high top plotHeight point.High
                    let lowY = RendererModel.normalize low high top plotHeight point.Low
                    let openY = RendererModel.normalize low high top plotHeight point.Open
                    let closeY = RendererModel.normalize low high top plotHeight point.Close
                    buckets[wickIndex].Add($"M {fixedText center} {fixedText highY} L {fixedText center} {fixedText lowY}")
                    buckets[wickIndex + 1].Add(
                        rectanglePath
                            (center - bodyWidth / 2.0)
                            (min openY closeY)
                            bodyWidth
                            (max 1.2 (abs (closeY - openY))))

            buckets |> Array.map (String.concat " ")

        let lineGeometry traceIndex (_, _, currentLines, _, _, _, _, _, low, high) =
            let _, _, points =
                currentLines
                |> Array.tryFind (fun (index, _, _) -> index = traceIndex)
                |> Option.defaultWith (fun () -> initialLinePoints |> Array.find (fun (index, _, _) -> index = traceIndex))
            points, low, high

        let linePaths traceIndex (trace: TaTraceSpec) geometry =
            let points, low, high = lineGeometry traceIndex geometry
            match trace.Kind with
            | TaTraceKind.Histogram ->
                let zeroY = RendererModel.normalize low high top plotHeight 0.0
                let barWidth = max 1.0 (slot * 0.64)
                let path predicate =
                    points
                    |> Array.choose (fun (index, point: TaLinePoint) ->
                        if predicate point.Value then
                            let x = slot * (float index + 0.18)
                            let valueY = RendererModel.normalize low high top plotHeight point.Value
                            Some(rectanglePath x (min zeroY valueY) barWidth (max 1.0 (abs (zeroY - valueY))))
                        else
                            None)
                    |> String.concat " "
                path (fun value -> value >= 0.0), path (fun value -> value < 0.0)
            | TaTraceKind.Volume ->
                let zeroY = RendererModel.normalize low high top plotHeight 0.0
                let barWidth = max 1.0 (slot * 0.64)
                (points
                 |> Array.map (fun (index, point: TaLinePoint) ->
                     let x = slot * (float index + 0.18)
                     let valueY = RendererModel.normalize low high top plotHeight point.Value
                     rectanglePath x (min zeroY valueY) barWidth (max 1.0 (abs (zeroY - valueY))))
                 |> String.concat " "), ""
            | TaTraceKind.Line ->
                (points
                 |> Array.map (fun (index, point: TaLinePoint) -> xAt index, RendererModel.normalize low high top plotHeight point.Value)
                 |> Array.mapi (fun index (x, y) -> (if index = 0 then "M" else "L") + " " + fixedText x + " " + fixedText y)
                 |> String.concat " "), ""
            | _ -> "", ""

        let lineLastValue traceIndex geometry =
            let points, _, _ = lineGeometry traceIndex geometry
            points
            |> Array.tryLast
            |> Option.map (snd >> _.Value >> fixedText)
            |> Option.defaultValue ""

        let pointHitCandidates (_, currentCandles, currentLines, _, _, _, _, _, low, high) =
            let dataRef (trace: TaTraceSpec) =
                if not (String.IsNullOrWhiteSpace trace.DataRef) then
                    trace.DataRef
                else
                    trace.CandleDataRefs
                    |> Option.map _.OpenRef
                    |> Option.defaultValue ""
            let scaleKey (temporal: TaTemporalPointPresentation option) =
                temporal |> Option.map _.ScaleKey |> Option.defaultValue ""
            let candles: TaPointHitCandidate array =
                currentCandles
                |> Array.map (fun (_, (trace: TaTraceSpec), slotIndex, _, point: TaCandlePoint) ->
                    { RowId = rowId
                      TraceId = trace.TraceId
                      DataRef = dataRef trace
                      EventTimeUtc = point.Timestamp
                      TraceKind = "CANDLESTICK"
                      Component = "BAR"
                      ScaleKey = scaleKey point.Temporal
                      Value =
                        SduiValue.Object(
                            Map
                                [ "o", SduiValue.Number point.Open
                                  "h", SduiValue.Number point.High
                                  "l", SduiValue.Number point.Low
                                  "c", SduiValue.Number point.Close
                                  "v", SduiValue.Number point.Volume ])
                      X = xAt slotIndex
                      MinimumY = RendererModel.normalize low high top plotHeight point.High
                      MaximumY = RendererModel.normalize low high top plotHeight point.Low })
            let lines: TaPointHitCandidate array =
                currentLines
                |> Array.collect (fun (_, (trace: TaTraceSpec), points) ->
                    let traceKind, component =
                        match trace.Kind with
                        | TaTraceKind.Line -> "LINE", "POINT"
                        | TaTraceKind.Histogram -> "HISTOGRAM", "POINT"
                        | TaTraceKind.Volume -> "VOLUME", "POINT"
                        | _ -> "", ""
                    if String.IsNullOrWhiteSpace traceKind then
                        [||]
                    else
                        points
                        |> Array.map (fun (slotIndex, point: TaLinePoint) ->
                            let valueY = RendererModel.normalize low high top plotHeight point.Value
                            let minimumY, maximumY =
                                match trace.Kind with
                                | TaTraceKind.Histogram
                                | TaTraceKind.Volume ->
                                    let zeroY = RendererModel.normalize low high top plotHeight 0.0
                                    min zeroY valueY, max zeroY valueY
                                | _ -> valueY, valueY
                            { RowId = rowId
                              TraceId = trace.TraceId
                              DataRef = dataRef trace
                              EventTimeUtc = point.Timestamp
                              TraceKind = traceKind
                              Component = component
                              ScaleKey = scaleKey point.Temporal
                              Value = SduiValue.Number point.Value
                              X = xAt slotIndex
                              MinimumY = minimumY
                              MaximumY = maximumY }))
            Array.append candles lines

        let markerCenter (placement: TaMarkerPlacement) low high =
            let size = 9.0
            let half = size / 2.0
            let laneStep = size + 2.0
            let x = xAt placement.SlotIndex
            let anchorY =
                match placement.Marker.Anchor with
                | TaMarkerAnchor.AboveBar -> RendererModel.normalize low high top plotHeight placement.Target.High
                | TaMarkerAnchor.BelowBar -> RendererModel.normalize low high top plotHeight placement.Target.Low
            let proposedY =
                match placement.Marker.Anchor with
                | TaMarkerAnchor.AboveBar -> anchorY - 4.0 - half - float placement.Lane * laneStep
                | TaMarkerAnchor.BelowBar -> anchorY + 4.0 + half + float placement.Lane * laneStep
            let y = max half (min (height - half) proposedY)
            x, y

        let markerShape zone (placement: TaMarkerPlacement) low high =
            let size = 9.0
            let half = size / 2.0
            let x, y = markerCenter placement low high
            let fill, fillOpacity =
                match placement.Marker.Fill with
                | TaMarkerFill.Solid -> placement.Marker.Color, "1"
                | TaMarkerFill.Outline -> "none", "1"
            let common =
                [ Attr.Create "data-testid" ("ta-marker-" + placement.TraceId + "-" + placement.Marker.MarkerId)
                  Attr.Create "data-marker-id" placement.Marker.MarkerId
                  Attr.Create "data-marker-position" (fixedText placement.Position)
                  Attr.Create "data-marker-slot" (string placement.SlotIndex)
                  Attr.Create "data-marker-event-time" placement.Marker.EventTimeUtc
                  Attr.Create "data-marker-lane" (string placement.Lane)
                  Attr.Create "data-marker-anchor" (if placement.Marker.Anchor = TaMarkerAnchor.AboveBar then "above-bar" else "below-bar")
                  Attr.Create "data-marker-shape" (TaMarkerCodec.shapeText placement.Marker.Shape)
                  Attr.Create "data-marker-fill" (TaMarkerCodec.fillText placement.Marker.Fill)
                  svgAttr "fill" fill
                  svgAttr "fill-opacity" fillOpacity
                  svgAttr "stroke" placement.Marker.Color
                  svgAttr "stroke-width" "1.4"
                  svgAttr "pointer-events" "all"
                  svgAttr "vector-effect" "non-scaling-stroke"
                  on.mouseMove (fun _ event ->
                      event.StopPropagation()
                      setCursorIndex (Some placement.SlotIndex))
                  on.click (fun _ event ->
                      event.StopPropagation()
                      commitCursorIndex placement.SlotIndex) ]
            let title =
                svgElement "title" [] [
                    text (RendererModel.markerTooltipTextWith (TaDisplayTimeFormatter.fullOrOriginal zone) placement)
                ]
            let elementName, geometry =
                match placement.Marker.Shape with
                | TaMarkerShape.Circle ->
                    "circle", [ svgAttr "cx" (fixedText x); svgAttr "cy" (fixedText y); svgAttr "r" (fixedText half) ]
                | TaMarkerShape.Square ->
                    "rect", [ svgAttr "x" (fixedText (x - half)); svgAttr "y" (fixedText (y - half)); svgAttr "width" (fixedText size); svgAttr "height" (fixedText size) ]
                | TaMarkerShape.Diamond ->
                    let points = $"{fixedText x},{fixedText (y - half)} {fixedText (x + half)},{fixedText y} {fixedText x},{fixedText (y + half)} {fixedText (x - half)},{fixedText y}"
                    "polygon", [ svgAttr "points" points ]
                | TaMarkerShape.TriangleUp
                | TaMarkerShape.TriangleDown ->
                    let points =
                        RendererModel.markerTrianglePoints placement.Marker.Shape x y half
                        |> Option.defaultValue [||]
                        |> Array.map (fun (pointX, pointY) -> $"{fixedText pointX},{fixedText pointY}")
                        |> String.concat " "
                    "polygon", [ svgAttr "points" points ]
            let contrastStroke = if palette.ThemeName = "dark" then "#f8fafc" else "#0f172a"
            let halo =
                svgElement elementName
                    ([ Attr.Create "data-marker-contrast-halo" "true"
                       Attr.Create "data-marker-halo-for" placement.Marker.MarkerId
                       svgAttr "fill" "none"
                       svgAttr "stroke" contrastStroke
                       svgAttr "stroke-width" "4.4"
                       svgAttr "stroke-opacity" "0.95"
                       svgAttr "pointer-events" "none"
                       svgAttr "vector-effect" "non-scaling-stroke" ] @ geometry)
                    []
            let semanticShape = svgElement elementName (common @ geometry) [ title ]
            svgElement "g" [ Attr.Create "data-marker-visual" placement.Marker.MarkerId ] [ halo; semanticShape ]

        let markerClusterSelection = Var.Create<Option<string * int>>(None)

        let markerClusterPosition low high (cluster: TaMarkerOverflowCluster) =
            let size = 9.0
            let half = size / 2.0
            let laneStep = size + 2.0
            let target = cluster.Markers[0].Target
            let anchorY =
                match cluster.Anchor with
                | TaMarkerAnchor.AboveBar -> RendererModel.normalize low high top plotHeight target.High
                | TaMarkerAnchor.BelowBar -> RendererModel.normalize low high top plotHeight target.Low
            let proposedY =
                match cluster.Anchor with
                | TaMarkerAnchor.AboveBar -> anchorY - 4.0 - half - float cluster.Lane * laneStep
                | TaMarkerAnchor.BelowBar -> anchorY + 4.0 + half + float cluster.Lane * laneStep
            xAt cluster.SlotIndex, max 8.0 (min (height - 8.0) proposedY)

        let markerLayer =
            View.Map2 (fun markerVisual zone -> markerVisual, zone) markerVisualState.View displayTime.Zone
            |> View.Map (fun (((placements: TaMarkerPlacement array), _, low, high), zone) ->
                let directPlacements, overflowClusters = RendererModel.markerPresentation placements
                svgElement "g" [
                    Attr.Create "data-testid" ("ta-marker-layer-" + rowId)
                    Attr.Create "data-marker-count" (string placements.Length)
                    Attr.Create "data-direct-marker-count" (string directPlacements.Length)
                    Attr.Create "data-marker-overflow-count" (string overflowClusters.Length)
                ] [
                    for placement in directPlacements do
                        yield markerShape zone placement low high
                    for cluster in overflowClusters do
                        let x, y = markerClusterPosition low high cluster
                        let hiddenCount = cluster.Markers.Length
                        let selectCluster index =
                            markerClusterSelection.Value <- Some(cluster.ClusterId, max 0 (min (hiddenCount - 1) index))
                        let toggleCluster () =
                            match markerClusterSelection.Value with
                            | Some(clusterId, _) when clusterId = cluster.ClusterId -> markerClusterSelection.Value <- None
                            | _ -> selectCluster 0
                        yield
                            svgElement "g" [
                                Attr.Create "data-testid" ("ta-marker-overflow-" + cluster.ClusterId)
                                Attr.Create "data-marker-overflow-count" (string hiddenCount)
                                Attr.Create "role" "button"
                                Attr.Create "tabindex" "0"
                                Attr.Create "aria-label" ($"{hiddenCount} additional markers. Activate to inspect.")
                                svgAttr "style" "cursor:pointer;"
                                on.mouseMove (fun _ event ->
                                    event.StopPropagation()
                                    setCursorIndex (Some cluster.SlotIndex))
                                on.click (fun _ event ->
                                    event.StopPropagation()
                                    commitCursorIndex cluster.SlotIndex
                                    toggleCluster ())
                                on.keyDown (fun _ event ->
                                    let key = event :?> KeyboardEvent
                                    match key.Key with
                                    | "Enter"
                                    | " " ->
                                        key.PreventDefault()
                                        toggleCluster ()
                                    | "ArrowDown"
                                    | "ArrowRight" ->
                                        key.PreventDefault()
                                        match markerClusterSelection.Value with
                                        | Some(clusterId, index) when clusterId = cluster.ClusterId -> selectCluster (index + 1)
                                        | _ -> selectCluster 0
                                    | "ArrowUp"
                                    | "ArrowLeft" ->
                                        key.PreventDefault()
                                        match markerClusterSelection.Value with
                                        | Some(clusterId, index) when clusterId = cluster.ClusterId -> selectCluster (index - 1)
                                        | _ -> selectCluster (hiddenCount - 1)
                                    | "Escape" ->
                                        key.PreventDefault()
                                        markerClusterSelection.Value <- None
                                    | _ -> ())
                            ] [
                                svgElement "rect" [
                                    svgAttr "x" (fixedText (x - 10.0)); svgAttr "y" (fixedText (y - 7.0))
                                    svgAttr "width" "20"; svgAttr "height" "14"; svgAttr "rx" "3"
                                    svgAttr "fill" palette.TooltipSurface; svgAttr "stroke" palette.TooltipBorder; svgAttr "stroke-width" "1.2"
                                    svgAttr "vector-effect" "non-scaling-stroke"
                                ] []
                                svgElement "text" [
                                    svgAttr "x" (fixedText x); svgAttr "y" (fixedText (y + 0.5))
                                    svgAttr "text-anchor" "middle"; svgAttr "dominant-baseline" "middle"
                                    svgAttr "font-family" "Consolas,monospace"; svgAttr "font-size" "8"
                                    svgAttr "font-weight" "700"; svgAttr "fill" palette.TooltipText
                                    svgAttr "pointer-events" "none"
                                ] [ text ("+" + string hiddenCount) ]
                                svgElement "title" [] [ text ($"{hiddenCount} additional markers") ]
                            ]
                    yield
                        markerClusterSelection.View
                        |> View.Map (function
                            | None -> Doc.Empty
                            | Some(clusterId, selectedIndex) ->
                                match overflowClusters |> Array.tryFind (fun cluster -> cluster.ClusterId = clusterId) with
                                | None -> Doc.Empty
                                | Some cluster ->
                                    let index = max 0 (min (cluster.Markers.Length - 1) selectedIndex)
                                    let selected = cluster.Markers[index]
                                    let x, y = markerClusterPosition low high cluster
                                    let textValue = RendererModel.markerTooltipTextWith (TaDisplayTimeFormatter.fullOrOriginal zone) selected
                                    let bounded = if textValue.Length <= 160 then textValue else textValue.Substring(0, 157) + "..."
                                    let boxX = max 6.0 (min 684.0 (x + 12.0))
                                    let boxY = max 4.0 (min (height - 28.0) (y - 12.0))
                                    svgElement "g" [
                                        Attr.Create "data-testid" "ta-marker-overflow-detail"
                                        Attr.Create "data-cluster-id" cluster.ClusterId
                                        Attr.Create "data-cluster-selected-index" (string index)
                                        Attr.Create "aria-live" "polite"
                                        svgAttr "pointer-events" "none"
                                    ] [
                                        svgElement "rect" [ svgAttr "x" (fixedText boxX); svgAttr "y" (fixedText boxY); svgAttr "width" "304"; svgAttr "height" "24"; svgAttr "rx" "3"; svgAttr "fill" palette.TooltipSurface; svgAttr "fill-opacity" "0.97"; svgAttr "stroke" palette.TooltipBorder; svgAttr "stroke-width" "0.8" ] []
                                        svgElement "text" [ svgAttr "x" (fixedText (boxX + 6.0)); svgAttr "y" (fixedText (boxY + 15.0)); svgAttr "fill" palette.TooltipText; svgAttr "font-family" "Consolas,monospace"; svgAttr "font-size" "9" ] [ text ($"{index + 1}/{cluster.Markers.Length} {bounded}") ]
                                    ] :> Doc)
                        |> Doc.EmbedView
                ])
            |> Doc.EmbedView

        let candlePathStates =
            initialCandleSeries
            |> Array.map (fun (traceIndex, trace, _, _, _) -> traceIndex, trace)
            |> Array.distinctBy fst
            |> Array.map (fun (traceIndex, trace) ->
                traceIndex,
                trace,
                (candlePaths traceIndex initialGeometry |> Array.map Var.Create))

        let lineVisualStates =
            initialLinePoints
            |> Array.map (fun (traceIndex, trace, _) ->
                let positivePath, negativePath = linePaths traceIndex trace initialGeometry
                traceIndex,
                trace,
                Var.Create positivePath,
                Var.Create negativePath,
                Var.Create(lineLastValue traceIndex initialGeometry))

        let mutable observedPreparedData = preparedData
        let mutable observedChartPixelHeight = chartPixelHeight.Value
        View.Map2 (fun currentData currentPixelHeight -> currentData, currentPixelHeight) dataView chartPixelHeight.View
        |> View.Sink (fun (currentData, currentPixelHeight) ->
            if not (Object.ReferenceEquals(currentData, observedPreparedData))
               || currentPixelHeight <> observedChartPixelHeight then
                observedPreparedData <- currentData
                observedChartPixelHeight <- currentPixelHeight
                let geometry = prepareGeometry currentPixelHeight currentData
                latestPointGeometry <- geometry
                let _, _, _, currentMarkerPlacements, currentOverviewStripePlacements, currentCursorReaders, currentLegendReaders, currentLatestLegendValues, currentLow, currentHigh = geometry

                let nextMarkerVisual = currentMarkerPlacements, currentOverviewStripePlacements, currentLow, currentHigh
                if markerVisualState.Value <> nextMarkerVisual then markerVisualState.Value <- nextMarkerVisual

                for index in 0 .. readerStates.Length - 1 do
                    readerStates[index].Value <- currentCursorReaders[index], currentLegendReaders[index], currentLatestLegendValues[index]

                for traceIndex, _, pathStates in candlePathStates do
                    let nextPaths = candlePaths traceIndex geometry
                    for index in 0 .. pathStates.Length - 1 do
                        if pathStates[index].Value <> nextPaths[index] then
                            pathStates[index].Value <- nextPaths[index]

                for traceIndex, trace, positivePathState, negativePathState, lastValueState in lineVisualStates do
                    let nextPositivePath, nextNegativePath = linePaths traceIndex trace geometry
                    let nextLastValue = lineLastValue traceIndex geometry
                    if positivePathState.Value <> nextPositivePath then positivePathState.Value <- nextPositivePath
                    if negativePathState.Value <> nextNegativePath then negativePathState.Value <- nextNegativePath
                    if lastValueState.Value <> nextLastValue then lastValueState.Value <- nextLastValue

                scheduleValueRefresh ())

        let mutable horizontalCursorElement: Element = null
        let mutable leftYAxisCursorElement: Element = null
        let mutable rightYAxisCursorElement: Element = null

        let yAxisCursorElements () =
            [| leftYAxisCursorElement; rightYAxisCursorElement |]
            |> Array.filter (isNull >> not)

        let hideHorizontalCursor () =
            if not (isNull horizontalCursorElement) then
                horizontalCursorElement.SetAttribute("visibility", "hidden")
            for cursor in yAxisCursorElements () do
                cursor.SetAttribute("data-ta-y-axis-cursor-visible", "false")
                (cursor |> As<HTMLElement>).Style.SetProperty("visibility", "hidden")

        let updateHorizontalCursor (element: Element) (event: MouseEvent) =
            let bounds = element.GetBoundingClientRect()
            if bounds.Height > 0.0 && not (isNull horizontalCursorElement) then
                let pointerYValue =
                    (float event.ClientY - float bounds.Top) * height / float bounds.Height
                    |> max 0.0
                    |> min height
                let pointerY = fixedText pointerYValue
                horizontalCursorElement.SetAttribute("y1", pointerY)
                horizontalCursorElement.SetAttribute("y2", pointerY)
                horizontalCursorElement.SetAttribute("visibility", "visible")
                let _, _, low, high = markerVisualState.Value
                match RendererModel.tryYAxisCursorValue top plotHeight low high pointerYValue with
                | Some value ->
                    let valueText = fixedText value
                    let topPercent = fixedText (pointerYValue * 100.0 / height) + "%"
                    for cursor in yAxisCursorElements () do
                        cursor.TextContent <- RendererModel.yAxisValueText value
                        cursor.SetAttribute("data-ta-y-axis-cursor-value", valueText)
                        cursor.SetAttribute("data-ta-y-axis-cursor-y", pointerY)
                        cursor.SetAttribute("data-ta-y-axis-cursor-visible", "true")
                        let style = (cursor |> As<HTMLElement>).Style
                        style.SetProperty("top", topPercent)
                        style.SetProperty("visibility", "visible")
                | None -> hideHorizontalCursor ()

        let plotSurface =
            (svgElement "svg" [
            svgAttr "viewBox" ("0 0 1000 " + fixedText height)
            svgAttr "preserveAspectRatio" "none"
            svgAttr "role" "img"
            svgAttr "tabindex" "0"
            svgAttr "aria-label" ("Composite TA row " + rowId)
            Attr.Create "data-testid" svgTestId
            Attr.Create TaPointActivation.SurfaceAttribute "true"
            Attr.Create "data-ptcs-ta-point-row-id" rowId
            Attr.Create "data-plot-surface-theme" palette.ThemeName
            Attr.Create "data-point-count" (string referenceTimestamps.Length)
            Attr.Dynamic "data-ta-guide-tool" (guideTool.View |> View.Map (Option.map RendererModel.chartGuideToolKey >> Option.defaultValue "none"))
            Attr.Dynamic
                "data-main-plot-interaction-mode"
                (mainPlotInteractionMode
                 |> View.Map (function
                     | TaMainPlotInteractionMode.Cursor -> "cursor"
                     | TaMainPlotInteractionMode.Resize -> "resize"))
            Attr.Dynamic
                "style"
                (View.Map2
                    (fun value mode ->
                        let cursor =
                            match mode with
                            | TaMainPlotInteractionMode.Cursor -> "crosshair"
                            | TaMainPlotInteractionMode.Resize -> "ew-resize"
                        "display:block; width:100%; height:" + string value + "px; background:" + palette.Surface + "; touch-action:none; user-select:none; cursor:" + cursor + ";")
                    chartPixelHeight.View
                    pointerMode)
            Attr.Handler "contextmenu" (fun element event ->
                event.PreventDefault()
                event.StopPropagation()
                hideHorizontalCursor ()
                setCursorIndex None
                if guideTool.Value.IsNone then onMainPlotContextMenu (element |> As<Element>) event)
            Attr.Handler "pointerdown" (fun element event ->
                if guideTool.Value.IsSome then
                    event.StopPropagation()
                    (element |> As<HTMLElement>).Focus()
                else onMainPlotPointerDown (element |> As<Element>) event)
            on.mouseMove (fun element event ->
                match if guideTool.Value.IsSome then TaMainPlotInteractionMode.Cursor else currentMainPlotInteractionMode () with
                | TaMainPlotInteractionMode.Cursor ->
                    let bounds = element.GetBoundingClientRect()
                    updateHorizontalCursor (element |> As<Element>) event
                    match RendererModel.cursorIndexFromClientX referenceTimestamps.Length bounds.Left bounds.Width event.ClientX with
                    | Some index -> setCursorIndex (Some index)
                    | None -> ()
                | TaMainPlotInteractionMode.Resize ->
                    hideHorizontalCursor ()
                    setCursorIndex None)
            on.mouseLeave (fun _ _ -> hideHorizontalCursor ())
            on.click (fun element event ->
                match guideTool.Value with
                | Some tool ->
                    event.PreventDefault()
                    event.StopPropagation()
                    consumeMainPlotClickSuppression () |> ignore
                    let bounds = element.GetBoundingClientRect()
                    let _, _, low, high = markerVisualState.Value
                    if bounds.Height > 0.0 then
                        let pointerY = (float event.ClientY - float bounds.Top) * height / float bounds.Height
                        match RendererModel.cursorIndexFromClientX referenceTimestamps.Length bounds.Left bounds.Width event.ClientX,
                              RendererModel.tryYAxisCursorValue top plotHeight low high pointerY with
                        | Some index, Some value ->
                            guides.Value <- { Tool=tool; RowId=rowId; Timestamp=referenceTimestamps[index]; Value=value } :: guides.Value
                        | _ -> ()
                | None when currentMainPlotInteractionMode () = TaMainPlotInteractionMode.Cursor
                   && not (consumeMainPlotClickSuppression ()) ->
                    let bounds = element.GetBoundingClientRect()
                    match RendererModel.cursorIndexFromClientX referenceTimestamps.Length bounds.Left bounds.Width event.ClientX with
                    | Some index -> commitCursorIndex index
                    | None -> ()
                    if bounds.Width > 0.0 && bounds.Height > 0.0 then
                        let pointX = (float event.ClientX - float bounds.Left) * width / float bounds.Width
                        let pointY = (float event.ClientY - float bounds.Top) * height / float bounds.Height
                        let candidates = pointHitCandidates latestPointGeometry
                        let preferredTraceId =
                            (event.Target |> As<Element>).GetAttribute(TaPointActivation.TraceAttribute)
                        candidates
                        |> RendererModel.tryNearestPointHitForTrace preferredTraceId pointX pointY
                        |> Option.iter (fun hit -> onPointActivated element hit candidates)
                | None -> ())
        ] [
            yield
                yAxisTicks
                |> View.Map (fun ticks ->
                    ticks
                    |> Array.map (fun (_, pixelY, _) ->
                        let y = fixedText pixelY
                        svgElement "line" [ svgAttr "x1" "0"; svgAttr "x2" "1000"; svgAttr "y1" y; svgAttr "y2" y; svgAttr "stroke" palette.Grid; svgAttr "stroke-width" "1" ] [])
                    |> Doc.Concat)
                |> Doc.EmbedView

            for traceIndex, trace, pathStates in candlePathStates do
                let traceTestId = "ta-candle-" + rowId + "-" + trace.TraceId
                let projectedColor = color traceIndex trace
                let styles =
                    if usesCandleSpan trace then
                        let native = hasCandleOption "nativeCandleEnvelope" trace
                        [| for prefix in ["normal"; "projected"] do
                               let envelope = native && prefix = "projected"
                               let ordinary = native && prefix = "normal"
                               let up, down = if ordinary then "#0f8a78", "#c2414b" elif envelope then "#00ff00", "#ff0000" else "#08604e", "#7e2732"
                               let bodyStroke color = if ordinary then "none" else color
                               let bodyStrokeWidth = if ordinary then "0" else "1.2"
                               yield prefix + "-up-wick", "none", up, "1.2", "1"
                               yield prefix + "-up-body", (if envelope then "none" else up), bodyStroke up, bodyStrokeWidth, "1"
                               yield prefix + "-down-wick", "none", down, "1.2", "1"
                               yield prefix + "-down-body", (if envelope then "none" else down), bodyStroke down, bodyStrokeWidth, "1" |]
                    else
                        [| "normal-up-wick", "none", "#0f8a78", "1.2", "1"
                           "normal-up-body", "#0f8a78", "none", "0", "1"
                           "normal-down-wick", "none", "#c2414b", "1.2", "1"
                           "normal-down-body", "#c2414b", "none", "0", "1"
                           "projected-up-wick", "none", projectedColor, "1.2", "1"
                           "projected-up-body", "#0f8a78", projectedColor, "1", "0.48"
                           "projected-down-wick", "none", projectedColor, "1.2", "1"
                           "projected-down-body", "#c2414b", projectedColor, "1", "0.48" |]
                for index in 0 .. styles.Length - 1 do
                    let part, fill, stroke, strokeWidth, fillOpacity = styles[index]
                    yield
                        svgElement "path" [
                            Attr.Create "data-testid" traceTestId
                            Attr.Create TaPointActivation.TraceAttribute trace.TraceId
                            Attr.Create "data-candle-part" part
                            Attr.Create "data-candle-role" (if hasCandleOption "nativeCandleEnvelope" trace then "native-envelope" elif hasCandleOption "pairedFormingCandle" trace then "forming" else "ordinary")
                            Attr.Create "data-candle-batched" "true"
                            Attr.Dynamic "d" pathStates[index].View
                            svgAttr "fill" fill
                            svgAttr "fill-opacity" fillOpacity
                            svgAttr "stroke" stroke
                            svgAttr "stroke-width" strokeWidth
                            svgAttr "vector-effect" "non-scaling-stroke"
                        ] []

            for traceIndex, trace, _ in initialLinePoints do
                let traceColor = color traceIndex trace
                let _, _, positivePathState, negativePathState, lastValueState = lineVisualStates |> Array.find (fun (index, _, _, _, _) -> index = traceIndex)
                let positivePath = positivePathState.View
                let negativePath = negativePathState.View
                let lastValue = lastValueState.View
                match trace.Kind with
                | TaTraceKind.Histogram ->
                    let histogramStyle =
                        TaHistogramTraceOptionsCodec.tryDecode trace.Options
                        |> Option.defaultValue
                            { PositiveColor = traceColor
                              NegativeColor = traceColor }
                    let traceTestId = "ta-trace-" + rowId + "-" + trace.TraceId
                    yield svgElement "path" [ Attr.Create "data-testid" traceTestId; Attr.Create TaPointActivation.TraceAttribute trace.TraceId; Attr.Create "data-histogram-polarity" "positive"; Attr.Dynamic "d" positivePath; Attr.Dynamic "data-last-value" lastValue; svgAttr "fill" histogramStyle.PositiveColor; svgAttr "fill-opacity" "0.74" ] []
                    yield svgElement "path" [ Attr.Create "data-testid" (traceTestId + "-negative"); Attr.Create TaPointActivation.TraceAttribute trace.TraceId; Attr.Create "data-histogram-polarity" "negative"; Attr.Dynamic "d" negativePath; svgAttr "fill" histogramStyle.NegativeColor; svgAttr "fill-opacity" "0.74" ] []
                | TaTraceKind.Volume ->
                    yield svgElement "path" [ Attr.Create "data-testid" ("ta-trace-" + rowId + "-" + trace.TraceId); Attr.Create TaPointActivation.TraceAttribute trace.TraceId; Attr.Dynamic "d" positivePath; Attr.Dynamic "data-last-value" lastValue; svgAttr "fill" traceColor; svgAttr "fill-opacity" "0.62" ] []
                | TaTraceKind.Line ->
                    let strokeWidthCssPixels = max 1.0 (min 2.0 trace.Width) |> fixedText
                    yield svgElement "path" [
                        Attr.Create "data-testid" ("ta-trace-" + rowId + "-" + trace.TraceId)
                        Attr.Create TaPointActivation.TraceAttribute trace.TraceId
                        Attr.Create "data-stroke-width-css-pixels" strokeWidthCssPixels
                        Attr.Dynamic "d" positivePath
                        Attr.Dynamic "data-last-value" lastValue
                        svgAttr "fill" "none"
                        svgAttr "stroke" traceColor
                        svgAttr "stroke-width" strokeWidthCssPixels
                        svgAttr "stroke-linejoin" "round"
                        svgAttr "stroke-linecap" "round"
                        svgAttr "vector-effect" "non-scaling-stroke"
                    ] []
                | _ -> ()

            yield markerLayer

            yield
                svgElement "rect" [
                    Attr.Create "data-testid" "ta-main-plot-range-preview"
                    Attr.Create "data-preview-row-id" rowId
                    Attr.Create "data-preview-visible" "false"
                    Attr.Create "data-preview-start-x" "0"
                    Attr.Create "data-preview-end-x" "0"
                    Attr.Create "data-preview-width" "0"
                    svgAttr "x" "0"
                    svgAttr "y" (fixedText top)
                    svgAttr "width" "0"
                    svgAttr "height" (fixedText plotHeight)
                    svgAttr "fill" palette.OverviewSelection
                    svgAttr "fill-opacity" "0.22"
                    svgAttr "stroke" palette.OverviewBoundary
                    svgAttr "stroke-width" "1"
                    svgAttr "vector-effect" "non-scaling-stroke"
                    svgAttr "visibility" "hidden"
                    svgAttr "pointer-events" "none"
                ] []

            yield
                svgElement "line" [
                    Attr.Create "data-testid" (svgTestId + "-crosshair")
                    Attr.Create "data-ta-shared-crosshair" "true"
                    svgAttr "x1" "0"
                    svgAttr "x2" "0"
                    svgAttr "visibility" "hidden"
                    svgAttr "y1" "0"
                    svgAttr "y2" (fixedText height)
                    svgAttr "stroke" palette.Cursor
                    svgAttr "stroke-width" "1"
                    svgAttr "stroke-dasharray" "3 3"
                    svgAttr "pointer-events" "none"
                ] []

            yield
                svgElement "line" [
                    Attr.Create "data-testid" (svgTestId + "-horizontal-cursor")
                    Attr.Create "data-ta-row-horizontal-cursor" "true"
                    Attr.Create "data-ta-row-horizontal-cursor-row-id" rowId
                    svgAttr "x1" "0"
                    svgAttr "x2" "1000"
                    svgAttr "y1" "0"
                    svgAttr "y2" "0"
                    svgAttr "visibility" "hidden"
                    svgAttr "stroke" palette.Cursor
                    svgAttr "stroke-width" "1"
                    svgAttr "stroke-dasharray" "3 3"
                    svgAttr "pointer-events" "none"
                    on.afterRender (fun node -> horizontalCursorElement <- node |> As<Element>)
                ] []

            yield
                View.Map2 (fun lines (_, _, low, high) ->
                    svgElement "g" [ Attr.Create "data-testid" ("ta-guide-layer-" + rowId); svgAttr "pointer-events" "none" ] [
                        for guide in lines do
                            let vertical, horizontal = RendererModel.chartGuideAxes rowId guide
                            let line orientation x1 y1 x2 y2 =
                                svgElement "line" [
                                    Attr.Create "data-ta-guide-orientation" orientation
                                    Attr.Create "data-ta-guide-origin-row" guide.RowId
                                    Attr.Create "data-ta-guide-time" guide.Timestamp
                                    Attr.Create "data-ta-guide-value" (fixedText guide.Value)
                                    svgAttr "x1" (fixedText x1); svgAttr "y1" (fixedText y1)
                                    svgAttr "x2" (fixedText x2); svgAttr "y2" (fixedText y2)
                                    svgAttr "stroke" palette.Cursor; svgAttr "stroke-width" "1"
                                    svgAttr "vector-effect" "non-scaling-stroke"
                                ] []
                            if vertical then
                                match referenceSlots.TryGetValue guide.Timestamp with
                                | true, index -> yield line "vertical" (xAt index) 0.0 (xAt index) height
                                | _ -> ()
                            if horizontal then
                                match RendererModel.tryChartGuideY top plotHeight low high guide.Value with
                                | Some y -> yield line "horizontal" 0.0 y width y
                                | None -> ()
                    ]) guides.View markerVisualState.View
                |> Doc.EmbedView
            ])

        let yAxis side =
            let textAlign = if side = "left" then "right" else "left"
            let padding = if side = "left" then "padding-right:6px;" else "padding-left:6px;"
            div [
                Attr.Create "data-testid" ("ta-y-axis-" + rowId + "-" + side)
                Attr.Create "data-ta-y-axis-side" side
                Attr.Create "data-ta-y-axis-row-id" rowId
                Attr.Dynamic "data-ta-y-axis-tick-count" (yAxisTicks |> View.Map (fun ticks -> string ticks.Length))
                Attr.Create "data-ta-y-axis-price-tick-size" (priceTickSize |> Option.map fixedText |> Option.defaultValue "")
                Attr.Dynamic "style" (
                    chartPixelHeight.View
                    |> View.Map (fun value ->
                        "box-sizing:border-box; position:relative; width:68px; min-width:68px; height:"
                        + string value
                        + "px; overflow:hidden; pointer-events:none; user-select:none; background:"
                        + palette.AxisSurface
                        + "; color:"
                        + palette.LegendText
                        + "; font-family:Consolas,monospace; font-size:10px; font-variant-numeric:tabular-nums;"))
            ] [
                yield
                    span [
                        Attr.Create "data-testid" ("ta-y-axis-cursor-" + rowId + "-" + side)
                        Attr.Create "data-ta-y-axis-cursor" "true"
                        Attr.Create "data-ta-y-axis-cursor-side" side
                        Attr.Create "data-ta-y-axis-cursor-row-id" rowId
                        Attr.Create "data-ta-y-axis-cursor-value" ""
                        Attr.Create "data-ta-y-axis-cursor-y" "0"
                        Attr.Create "data-ta-y-axis-cursor-visible" "false"
                        attr.style (
                            "box-sizing:border-box; position:absolute; top:0; left:2px; right:2px; z-index:2; height:16px; line-height:16px; padding:0 3px; overflow:hidden; text-overflow:ellipsis; white-space:nowrap; text-align:"
                            + textAlign
                            + "; transform:translateY(-50%); visibility:hidden; pointer-events:none; border-radius:2px; background:"
                            + palette.Cursor
                            + "; color:"
                            + palette.Surface
                            + "; font-weight:600;")
                        on.afterRender (fun node ->
                            if side = "left" then leftYAxisCursorElement <- node |> As<Element>
                            else rightYAxisCursorElement <- node |> As<Element>)
                    ] [ text "" ]
                yield
                    yAxisTicks
                    |> View.Map (fun ticks ->
                        ticks
                        |> Array.mapi (fun index (value, _, y) ->
                            let translate =
                                if index = 0 then "translateY(0)"
                                elif index = ticks.Length - 1 then "translateY(-100%)"
                                else "translateY(-50%)"
                            span [
                                Attr.Create "data-ta-y-axis-tick-index" (string index)
                                Attr.Create "data-ta-y-axis-value" (fixedText value)
                                attr.style (
                                    "box-sizing:border-box; position:absolute; top:"
                                    + fixedText y
                                    + "%; left:0; width:100%; height:14px; line-height:14px; overflow:hidden; text-overflow:ellipsis; white-space:nowrap; text-align:"
                                    + textAlign
                                    + "; transform:"
                                    + translate
                                    + "; "
                                    + padding)
                            ] [ text (RendererModel.yAxisValueText value) ])
                        |> Doc.Concat)
                    |> Doc.EmbedView
            ]

        let chart =
            div [
                Attr.Create "data-testid" ("ta-chart-with-y-axes-" + rowId)
                Attr.Create "data-ta-bilateral-y-axis" "true"
                Attr.Dynamic "style" (
                    chartPixelHeight.View
                    |> View.Map (fun value ->
                        "display:grid; grid-template-columns:68px minmax(0,1fr) 68px; width:100%; height:"
                        + string value
                        + "px; min-width:0; overflow:hidden;"))
            ] [
                yAxis "left"
                div [ attr.style "min-width:0; overflow:hidden;" ] [ plotSurface ]
                yAxis "right"
            ]

        chart,
        referenceTimestamps,
        (traces
         |> Array.mapi (fun index _ ->
             fun cursorIndex ->
                  let currentReader, _, _ = readerStates[index].Value
                  currentReader cursorIndex)),
        (traces
         |> Array.mapi (fun index _ ->
             fun cursorIndex ->
                  let _, currentReader, _ = readerStates[index].Value
                  currentReader cursorIndex)),
        (traces
         |> Array.mapi (fun index _ ->
             fun () ->
                  let _, _, current = readerStates[index].Value
                  current)),
        (fun cursorIndex ->
            let placements, stripes, _, _ = markerVisualState.Value
            RendererModel.cursorEventItemsWith
                (TaDisplayTimeFormatter.fullOrOriginal (displayTime.Current ()))
                cursorIndex
                traces
                placements
                stripes)

    let compositeSvgReactivePreparedLiveWithYAxisTicks priceTickSize yBounds palette displayTime rowId isBaseRow traces preparedData dataView referenceTimestamps cursorIndex setCursorIndex commitCursorIndex chartPixelHeight scheduleValueRefresh mainPlotInteractionMode currentMainPlotInteractionMode onMainPlotPointerDown onMainPlotContextMenu consumeMainPlotClickSuppression onPointActivated =
        compositeSvgReactivePreparedLiveWithGuides (Var.Create None) (Var.Create []) priceTickSize yBounds palette displayTime rowId isBaseRow traces preparedData dataView referenceTimestamps referenceTimestamps cursorIndex setCursorIndex commitCursorIndex chartPixelHeight scheduleValueRefresh mainPlotInteractionMode currentMainPlotInteractionMode onMainPlotPointerDown onMainPlotContextMenu consumeMainPlotClickSuppression onPointActivated

    let compositeSvgReactivePreparedLiveWithYAxis yBounds palette displayTime rowId isBaseRow traces preparedData dataView referenceTimestamps cursorIndex setCursorIndex commitCursorIndex chartPixelHeight scheduleValueRefresh mainPlotInteractionMode currentMainPlotInteractionMode onMainPlotPointerDown onMainPlotContextMenu consumeMainPlotClickSuppression onPointActivated =
        compositeSvgReactivePreparedLiveWithYAxisTicks None yBounds palette displayTime rowId isBaseRow traces preparedData dataView referenceTimestamps cursorIndex setCursorIndex commitCursorIndex chartPixelHeight scheduleValueRefresh mainPlotInteractionMode currentMainPlotInteractionMode onMainPlotPointerDown onMainPlotContextMenu consumeMainPlotClickSuppression onPointActivated

    let compositeSvgReactivePreparedLiveWithHeightPaletteAndActivation palette displayTime rowId isBaseRow traces preparedData dataView referenceTimestamps cursorIndex setCursorIndex commitCursorIndex chartPixelHeight scheduleValueRefresh mainPlotInteractionMode currentMainPlotInteractionMode onMainPlotPointerDown onMainPlotContextMenu consumeMainPlotClickSuppression onPointActivated =
        compositeSvgReactivePreparedLiveWithYAxis (None, None) palette displayTime rowId isBaseRow traces preparedData dataView referenceTimestamps cursorIndex setCursorIndex commitCursorIndex chartPixelHeight scheduleValueRefresh mainPlotInteractionMode currentMainPlotInteractionMode onMainPlotPointerDown onMainPlotContextMenu consumeMainPlotClickSuppression onPointActivated

    let compositeSvgReactivePreparedLiveWithHeightPalette palette displayTime rowId isBaseRow traces preparedData dataView referenceTimestamps cursorIndex setCursorIndex commitCursorIndex chartPixelHeight scheduleValueRefresh =
        let interactionMode = Var.Create TaMainPlotInteractionMode.Cursor
        compositeSvgReactivePreparedLiveWithHeightPaletteAndActivation palette displayTime rowId isBaseRow traces preparedData dataView referenceTimestamps cursorIndex setCursorIndex commitCursorIndex chartPixelHeight scheduleValueRefresh interactionMode.View (fun () -> interactionMode.Value) (fun _ _ -> ()) (fun _ _ -> interactionMode.Value <- RendererModel.toggleMainPlotInteractionMode interactionMode.Value) (fun () -> false) (fun _ _ _ -> ())

    let compositeSvgReactivePreparedLiveWithHeight rowId isBaseRow traces preparedData dataView referenceTimestamps cursorIndex setCursorIndex commitCursorIndex chartPixelHeight scheduleValueRefresh =
        let zone = Var.Create SduiDisplayTimeZone.Utc
        compositeSvgReactivePreparedLiveWithHeightPalette lightPlotPalette { Zone = zone.View; Current = fun () -> zone.Value } rowId isBaseRow traces preparedData dataView referenceTimestamps cursorIndex setCursorIndex commitCursorIndex chartPixelHeight scheduleValueRefresh

    let compositeSvgReactivePreparedLiveWithValueRefresh rowId isBaseRow (traces: TaTraceSpec array) preparedData dataView referenceTimestamps cursorIndex setCursorIndex commitCursorIndex scheduleValueRefresh =
        let hasCandles = traces |> Array.exists (fun trace -> trace.Kind = TaTraceKind.Candlestick)
        let height = Var.Create(if hasCandles then 250 else 112)
        compositeSvgReactivePreparedLiveWithHeight rowId isBaseRow traces preparedData dataView referenceTimestamps cursorIndex setCursorIndex commitCursorIndex height scheduleValueRefresh

    let compositeSvgReactivePreparedLive rowId isBaseRow traces preparedData dataView referenceTimestamps cursorIndex setCursorIndex commitCursorIndex =
        compositeSvgReactivePreparedLiveWithValueRefresh rowId isBaseRow traces preparedData dataView referenceTimestamps cursorIndex setCursorIndex commitCursorIndex ignore

    let compositeSvgReactivePrepared rowId isBaseRow traces data referenceTimestamps cursorIndex setCursorIndex commitCursorIndex =
        let preparedData = RendererModel.prepareData data
        let dataState = Var.Create preparedData
        compositeSvgReactivePreparedLive rowId isBaseRow traces preparedData dataState.View referenceTimestamps cursorIndex setCursorIndex commitCursorIndex

    let compositeSvgReactive rowId traces data referenceTimestamps cursorIndex setCursorIndex commitCursorIndex =
        let chart, timestamps, _, _, _, _ = compositeSvgReactivePrepared rowId false traces data referenceTimestamps cursorIndex setCursorIndex commitCursorIndex
        chart, timestamps

    let compositeSvg rowId traces data referenceTimestamps cursorIndex setCursorIndex commitCursorIndex =
        let cursor = Var.Create cursorIndex
        compositeSvgReactive rowId traces data referenceTimestamps cursor.View setCursorIndex commitCursorIndex

    let renderRowReactivePreparedLiveWithGuidesAndPreview boundaryPreview (guideTool: Var<TaChartGuideTool option>) (guides: Var<TaChartGuide list>) palette (displayTime: TaRendererDisplayTime) (state: RuntimeState) (ui: TaRendererUiState) preparedData (dataView: View<TaPreparedRendererData>) visibleTimestamps cursorIndex setCursorIndex commitCursorIndex showSharedTimeAxis isBaseRow (rowHeight: Var<int>) scheduleValueRefresh registerLegendElement mainPlotInteractionMode currentMainPlotInteractionMode onMainPlotPointerDown onMainPlotContextMenu consumeMainPlotClickSuppression onPointActivated (row: TaRowSpec) =
        let traces =
            RendererModel.effectiveTraces row
            |> Array.filter (fun trace ->
                let key = row.RowId, trace.TraceId
                trace.Visible && not (Set.contains key ui.HiddenTraces) && not (Set.contains key ui.RemovedTraces))
        let hasCursorEventCapability =
            traces
            |> Array.exists (fun trace -> trace.Kind = TaTraceKind.Marker || trace.Kind = TaTraceKind.OverviewStripe)
        let yBounds = RendererModel.rowYAxisBounds row
        let instrument = state.Document |> Option.map (fun document -> (RendererModel.queryDraft document.DefaultView).Instrument) |> Option.defaultValue ""
        let priceTickSize = RendererModel.priceYAxisTickSize instrument yBounds traces
        let fullTimeline =
            if traces |> Array.exists (fun trace -> Map.tryFind "nativeCandleEnvelope" trace.Options = Some(SduiValue.Bool true)) then
                state.Document |> Option.map (fun document -> RendererModel.referenceTimelineForDocumentPrepared document preparedData) |> Option.defaultValue visibleTimestamps
            else visibleTimestamps
        let chart, timestamps, cursorReaders, legendReaders, latestLegendReaders, markerCursorReader = compositeSvgReactivePreparedLiveWithGuides guideTool guides priceTickSize yBounds palette displayTime row.RowId isBaseRow traces preparedData dataView fullTimeline visibleTimestamps cursorIndex setCursorIndex commitCursorIndex rowHeight scheduleValueRefresh mainPlotInteractionMode currentMainPlotInteractionMode onMainPlotPointerDown onMainPlotContextMenu consumeMainPlotClickSuppression onPointActivated
        let title = rowTitle row traces
        let heightBounds = RendererModel.rowHeightBounds row traces
        let cursorTag =
            div [
                Attr.Create "data-testid" ("ta-row-cursor-label-" + row.RowId)
                Attr.Create "data-ta-row-cursor-label" "true"
                Attr.Create "data-ta-row-cursor-row-id" row.RowId
                Attr.Create "data-fixed-css-overlay" "true"
                attr.style (rowCursorTagStyle "50" false)
            ] [
                span [
                    Attr.Create "data-testid" ("ta-row-cursor-date-" + row.RowId)
                    Attr.Create "data-ta-row-cursor-date" "true"
                    attr.style "display:block; width:80px; height:12px; line-height:12px; overflow:hidden;"
                ] [ text "Unavailable" ]
                span [
                    Attr.Create "data-testid" ("ta-row-cursor-time-" + row.RowId)
                    Attr.Create "data-ta-row-cursor-clock" "true"
                    attr.style "display:block; width:80px; height:12px; line-height:12px; overflow:hidden;"
                ] [ text "Unavailable" ]
            ]
        let rowPlot =
            div [
                Attr.Create "data-testid" ("ta-row-plot-shell-" + row.RowId)
                attr.style "position:relative; display:flex; flex-direction:column; min-width:0; overflow:hidden;"
            ] [
                yield div [
                    Attr.Create "data-testid" ("ta-row-cursor-gutter-" + row.RowId)
                    Attr.Create "data-fixed-height" "32"
                    Attr.Create "data-plot-surface-theme" palette.ThemeName
                    attr.style ("box-sizing:border-box; height:32px; min-height:32px; max-height:32px; flex:0 0 32px; border-bottom:1px solid " + palette.Grid + "; background:" + palette.AxisSurface + ";")
                ] []
                yield cursorTag
                yield div [
                    Attr.Create "data-testid" ("ta-row-ofi-band-" + row.RowId)
                    Attr.Create "data-ta-row-ofi-band" "true"
                    Attr.Create "data-ta-row-ofi-row-id" row.RowId
                    Attr.Create "data-ta-row-cursor-events" "true"
                    Attr.Create "data-cursor-event-capability" (if hasCursorEventCapability then "available" else "unavailable")
                    Attr.Create "data-marker-event-count" "0"
                    Attr.Create "data-fixed-height" "24"
                    attr.style ("box-sizing:border-box; display:flex; align-items:center; gap:4px; height:24px; min-height:24px; max-height:24px; flex:0 0 24px; padding:2px 8px; border-bottom:1px solid " + palette.Grid + "; background:" + palette.AxisSurface + "; overflow:hidden; white-space:nowrap; font-family:Consolas,monospace; font-size:10px; color:" + palette.LegendText + ";")
                ] [
                    yield span [
                        Attr.Create "data-ta-row-ofi-empty" "true"
                        Attr.Create "data-cursor-event-state" (if hasCursorEventCapability then "none" else "unavailable")
                        attr.style "display:inline-flex; align-items:center; height:18px; color:#708198;"
                    ] [ text "" ]
                    for index in 0 .. RendererModel.MarkerCursorItemBudget - 1 do
                        yield span [
                            Attr.Create "data-ta-row-ofi-item-index" (string index)
                            Attr.Create "hidden" "hidden"
                            attr.style ("display:inline-flex; align-items:center; max-width:220px; height:18px; padding:0 5px; border:1px solid " + palette.Border + "; border-radius:3px; overflow:hidden; text-overflow:ellipsis; white-space:nowrap;")
                        ] [ text "" ]
                    yield span [
                        Attr.Create "data-ta-row-ofi-overflow" "true"
                        Attr.Create "hidden" "hidden"
                        attr.style ("display:inline-flex; align-items:center; height:18px; padding:0 5px; border:1px solid " + palette.Border + "; border-radius:3px; white-space:nowrap;")
                    ] [ text "" ]
                ]
                yield chart
                if showSharedTimeAxis then
                    yield mainTradingTimeAxisWithPalette palette displayTime state.Document row dataView timestamps rowHeight.View
            ]
        let children = [ rowPlot :> Doc ]
        let metadata =
            View.Map2 (fun currentData zone -> currentData, zone) dataView displayTime.Zone
            |> View.Map (fun (currentData, zone) ->
                span [ attr.style "display:inline-flex; align-items:center; gap:6px 10px; flex:0 0 auto; flex-wrap:nowrap; white-space:nowrap;" ] [
                    for value in RendererModel.rowTemporalMetadataPrepared row currentData do
                        let availability = value.AvailableAtUtc |> Option.map (TaDisplayTimeFormatter.compactOrOriginal zone) |> Option.defaultValue "unknown"
                        let quality = value.Quality |> Option.defaultValue "unknown"
                        yield
                            span [
                                Attr.Create "data-testid" ("ta-row-meta-" + row.RowId + "-" + value.ScaleKey)
                                Attr.Create "data-scale-key" value.ScaleKey
                                Attr.Create "data-finality" value.Finality
                                Attr.Create "data-quality" quality
                                Attr.Create "data-display-time-zone" (SduiDisplayTimeZone.id zone)
                                attr.title (RendererModel.temporalDetailWith (TaDisplayTimeFormatter.fullOrOriginal zone) value)
                                attr.style "display:inline-flex; align-items:center; min-height:20px; padding:1px 6px; border:1px solid #bcc9d8; border-radius:4px; background:#f7fafc; color:#465b74; font-family:Consolas,monospace; font-size:10px; white-space:nowrap;"
                            ] [ text (value.ScaleKey + " | " + value.Finality + " | " + quality + " | frontier " + TaDisplayTimeFormatter.compactOrOriginal zone value.ObservedThroughUtc + " | available " + availability) ]
                ] :> Doc)
            |> Doc.EmbedView
        let legend =
            div [
                Attr.Create "data-testid" ("ta-row-values-" + row.RowId)
                Attr.Create "data-ta-row-values" "true"
                Attr.Create "data-auto-height" "true"
                Attr.Create "data-plot-surface-theme" palette.ThemeName
                attr.style ("box-sizing:border-box; display:flex; align-items:center; align-content:center; gap:4px 14px; min-height:30px; padding:4px 8px; border-top:1px solid " + palette.Grid + "; border-bottom:1px solid " + palette.Grid + "; background:" + palette.AxisSurface + "; overflow:visible; flex-wrap:wrap; white-space:normal; font-family:Consolas,monospace; font-size:11px; line-height:16px; color:" + palette.LegendText + ";")
                on.afterRender registerLegendElement
            ] [
                let initialPresentation =
                    if timestamps.Length = 0 then None
                    else latestLegendReaders |> Array.tryPick (fun readLatest -> readLatest ())
                let initialTimestamp =
                    initialPresentation
                    |> Option.map (fun value -> TaDisplayTimeFormatter.fullOrOriginal (displayTime.Current ()) value.Timestamp)
                    |> Option.defaultValue "Unavailable"
                yield
                    span [
                        Attr.Create "data-testid" ("ta-row-data-time-" + row.RowId)
                        Attr.Create "data-ta-row-data-time" "true"
                        Attr.Create "data-ta-row-data-time-row-id" row.RowId
                        Attr.Dynamic "data-display-time-zone" (displayTime.Zone |> View.Map SduiDisplayTimeZone.id)
                        attr.style "display:inline-block; width:19ch; min-width:19ch; max-width:19ch; overflow:hidden; white-space:nowrap; font-variant-numeric:tabular-nums; font-weight:650;"
                    ] [ text initialTimestamp ]
                for index in 0 .. traces.Length - 1 do
                    let trace = traces[index]
                    if trace.Kind <> TaTraceKind.Marker && trace.Kind <> TaTraceKind.OverviewStripe then
                        let label = if String.IsNullOrWhiteSpace trace.Label then trace.TraceId else trace.Label
                        let initialValue =
                            if timestamps.Length = 0 then "Unavailable"
                            else latestLegendReaders[index] () |> Option.map _.Value |> Option.defaultValue "Unavailable"
                        let valueWidth =
                            match trace.Kind with
                            | TaTraceKind.Candlestick -> "46ch"
                            | _ -> "16ch"
                        let legendColors = RendererModel.traceLegendColors palette.LegendText index trace
                        let legendColor = RendererModel.legendColorForValue legendColors initialValue
                        yield
                            span [
                                Attr.Create "data-testid" ("ta-row-value-" + row.RowId + "-" + trace.TraceId)
                                Attr.Create "data-ta-row-value-token" "true"
                                attr.style ("display:inline-flex; align-items:baseline; gap:4px; flex:0 0 auto; height:20px; line-height:20px; white-space:nowrap;color:" + legendColor + ";")
                            ] [
                                span [ Attr.Create "data-ta-row-value-label" "true"; attr.style "font-weight:650;" ] [ text label ]
                                span [
                                    Attr.Create "data-ta-row-value-index" (string index)
                                    Attr.Create "data-ta-row-value-row-id" row.RowId
                                    Attr.Create "data-ta-row-value-text" "true"
                                    Attr.Create "data-legend-positive-color" (fst legendColors)
                                    Attr.Create "data-legend-negative-color" (snd legendColors)
                                    Attr.Create "data-legend-current-color" legendColor
                                    Attr.Create "data-value-state" (if initialValue = "Unavailable" then "undefined" else "defined")
                                    attr.title (label + " value")
                                    attr.style ("display:inline-block; width:" + valueWidth + "; min-width:" + valueWidth + "; max-width:" + valueWidth + "; overflow:hidden; text-overflow:ellipsis; white-space:nowrap; font-variant-numeric:tabular-nums;")
                                ] [ text initialValue ]
                            ]
            ]
        let axisExtraHeight =
            if not showSharedTimeAxis then 0
            elif RendererModel.rowCalendarScalePrepared row preparedData > 60.0 then 16
            else 35
        let frameHeight = rowHeight.View |> View.Map (fun value -> value + 114 + axisExtraHeight)
        div [
            Attr.Create "data-testid" ("ta-row-shell-" + row.RowId)
            attr.style "display:flex; flex-direction:column; min-width:0;"
            Attr.Handler "keydown" (fun _ event ->
                let key = event |> As<KeyboardEvent>
                if key.Key = "Escape" && guideTool.Value.IsSome then
                    key.PreventDefault()
                    key.StopPropagation()
                    guideTool.Value <- None)
        ] [
            chartFrame title [ metadata ] legend ("ta-row-" + row.RowId) frameHeight children
            div [
                Attr.Create "data-testid" ("ta-guide-tools-" + row.RowId)
                attr.style ("display:flex; justify-content:flex-end; flex-wrap:wrap; gap:4px; padding:3px 8px; background:" + palette.AxisSurface + ";")
            ] [
                yield boundaryTimeLabelsWithPreview palette displayTime ("ta-main-boundary-times-" + row.RowId) row.RowId ("首根 ","末根 ")
                    (View.Const(RendererModel.visibleBoundaryTimes visibleTimestamps {StartIndex=0;Count=visibleTimestamps.Length} |> Option.map (fun (first,last) -> first,last,false)))
                    boundaryPreview
                for tool, label in [ TaChartGuideTool.Vertical,"垂直線"; TaChartGuideTool.Horizontal,"水平線"; TaChartGuideTool.Cross,"十字線" ] do
                    yield button [
                        attr.``type`` "button"
                        Attr.Create "data-testid" ("ta-guide-" + RendererModel.chartGuideToolKey tool + "-" + row.RowId)
                        Attr.Dynamic "aria-pressed" (guideTool.View |> View.Map (fun current -> if current = Some tool then "true" else "false"))
                        Attr.Dynamic "style" (guideTool.View |> View.Map (fun current ->
                            "padding:2px 7px; border:1px solid " + palette.Border + "; border-radius:3px; cursor:pointer; color:" + palette.LegendText + "; background:"
                            + (if current = Some tool then palette.OverviewSelection else palette.Surface) + ";"))
                        on.click (fun _ _ -> guideTool.Value <- RendererModel.toggleChartGuideTool tool guideTool.Value)
                    ] [ text label ]
                yield button [
                    attr.``type`` "button"
                    Attr.Create "data-testid" ("ta-guide-clear-" + row.RowId)
                    attr.title "清除所有同步圖表的輔助線"
                    on.click (fun _ _ -> guides.Value <- [])
                ] [ text "清除線" ]
            ]
            rowResizeHandle row.RowId heightBounds rowHeight
        ], cursorReaders, legendReaders, latestLegendReaders, markerCursorReader

    let renderRowReactivePreparedLiveWithGuides guideTool guides palette displayTime state ui preparedData dataView visibleTimestamps cursorIndex setCursorIndex commitCursorIndex showSharedTimeAxis isBaseRow rowHeight scheduleValueRefresh registerLegendElement mainPlotInteractionMode currentMainPlotInteractionMode onMainPlotPointerDown onMainPlotContextMenu consumeMainPlotClickSuppression onPointActivated row =
        renderRowReactivePreparedLiveWithGuidesAndPreview (View.Const None) guideTool guides palette displayTime state ui preparedData dataView visibleTimestamps cursorIndex setCursorIndex commitCursorIndex showSharedTimeAxis isBaseRow rowHeight scheduleValueRefresh registerLegendElement mainPlotInteractionMode currentMainPlotInteractionMode onMainPlotPointerDown onMainPlotContextMenu consumeMainPlotClickSuppression onPointActivated row

    let renderRowReactivePreparedLiveWithHeightPaletteAndActivation palette displayTime state ui preparedData dataView visibleTimestamps cursorIndex setCursorIndex commitCursorIndex showSharedTimeAxis isBaseRow rowHeight scheduleValueRefresh registerLegendElement mainPlotInteractionMode currentMainPlotInteractionMode onMainPlotPointerDown onMainPlotContextMenu consumeMainPlotClickSuppression onPointActivated row =
        renderRowReactivePreparedLiveWithGuides (Var.Create None) (Var.Create []) palette displayTime state ui preparedData dataView visibleTimestamps cursorIndex setCursorIndex commitCursorIndex showSharedTimeAxis isBaseRow rowHeight scheduleValueRefresh registerLegendElement mainPlotInteractionMode currentMainPlotInteractionMode onMainPlotPointerDown onMainPlotContextMenu consumeMainPlotClickSuppression onPointActivated row

    let renderRowReactivePreparedLiveWithHeightPalette palette displayTime state ui preparedData dataView visibleTimestamps cursorIndex setCursorIndex commitCursorIndex showSharedTimeAxis isBaseRow rowHeight scheduleValueRefresh registerLegendElement row =
        let interactionMode = Var.Create TaMainPlotInteractionMode.Cursor
        renderRowReactivePreparedLiveWithHeightPaletteAndActivation palette displayTime state ui preparedData dataView visibleTimestamps cursorIndex setCursorIndex commitCursorIndex showSharedTimeAxis isBaseRow rowHeight scheduleValueRefresh registerLegendElement interactionMode.View (fun () -> interactionMode.Value) (fun _ _ -> ()) (fun _ _ -> interactionMode.Value <- RendererModel.toggleMainPlotInteractionMode interactionMode.Value) (fun () -> false) (fun _ _ _ -> ()) row

    let renderRowReactivePreparedLiveWithHeight state ui preparedData dataView visibleTimestamps cursorIndex setCursorIndex commitCursorIndex showSharedTimeAxis isBaseRow rowHeight scheduleValueRefresh registerLegendElement row =
        let zone = Var.Create SduiDisplayTimeZone.Utc
        renderRowReactivePreparedLiveWithHeightPalette lightPlotPalette { Zone = zone.View; Current = fun () -> zone.Value } state ui preparedData dataView visibleTimestamps cursorIndex setCursorIndex commitCursorIndex showSharedTimeAxis isBaseRow rowHeight scheduleValueRefresh registerLegendElement row

    let renderRowReactivePreparedLiveWithValueRefresh (state: RuntimeState) (ui: TaRendererUiState) preparedData (dataView: View<TaPreparedRendererData>) visibleTimestamps cursorIndex setCursorIndex commitCursorIndex showSharedTimeAxis isBaseRow scheduleValueRefresh (row: TaRowSpec) =
        let traces =
            RendererModel.effectiveTraces row
            |> Array.filter (fun trace ->
                let key = row.RowId, trace.TraceId
                trace.Visible && not (Set.contains key ui.HiddenTraces) && not (Set.contains key ui.RemovedTraces))
        let height = Var.Create((RendererModel.rowHeightBounds row traces).DefaultHeight)
        renderRowReactivePreparedLiveWithHeight state ui preparedData dataView visibleTimestamps cursorIndex setCursorIndex commitCursorIndex showSharedTimeAxis isBaseRow height scheduleValueRefresh ignore row

    let renderRowReactivePreparedLive state ui preparedData dataView visibleTimestamps cursorIndex setCursorIndex commitCursorIndex showSharedTimeAxis isBaseRow row =
        renderRowReactivePreparedLiveWithValueRefresh state ui preparedData dataView visibleTimestamps cursorIndex setCursorIndex commitCursorIndex showSharedTimeAxis isBaseRow ignore row

    let renderRowReactivePrepared (state: RuntimeState) (ui: TaRendererUiState) visibleTimestamps cursorIndex setCursorIndex commitCursorIndex showSharedTimeAxis isBaseRow (row: TaRowSpec) =
        let dataState = Var.Create(RendererModel.prepareData state.Data)
        renderRowReactivePreparedLive state ui dataState.Value dataState.View visibleTimestamps cursorIndex setCursorIndex commitCursorIndex showSharedTimeAxis isBaseRow row

    let renderRowReactive (state: RuntimeState) (ui: TaRendererUiState) visibleTimestamps cursorIndex setCursorIndex commitCursorIndex showSharedTimeAxis (row: TaRowSpec) =
        renderRowReactivePrepared state ui visibleTimestamps cursorIndex setCursorIndex commitCursorIndex showSharedTimeAxis false row
        |> fun (rowDoc, _, _, _, _) -> rowDoc

    let renderRow state ui visibleTimestamps setCursorIndex commitCursorIndex showSharedTimeAxis row =
        let cursor = Var.Create ui.CursorIndex
        renderRowReactive state ui visibleTimestamps cursor.View setCursorIndex commitCursorIndex showSharedTimeAxis row

    let renderGlobalOverviewBootstrapStateWithDisplayTimeZone
        (displayTimeZone: View<SduiDisplayTimeZone>)
        (overview: View<TaGlobalCoverageOverview option>) =
        ensureAxisResizeTracking ()
        overview
        |> View.Map (function
            | None ->
                div [
                    Attr.Create "data-testid" "ta-global-overview-bootstrap"
                    Attr.Create "data-global-overview-source" "bootstrap"
                    Attr.Create "data-global-phase" "phase-1-loading"
                    Attr.Create "data-bootstrap-authoritative" "false"
                    attr.style "display:grid; gap:4px; min-width:0;"
                ] [
                    div [
                        Attr.Create "data-testid" "ta-global-overview-loading"
                        attr.style "height:18px; color:#40536d; font-family:Consolas,monospace; font-size:10px; line-height:18px;"
                    ] [
                        strong [] [ text "GLOBAL" ]
                        span [ attr.style "margin-left:8px;" ] [ text "Waiting for actual overview…" ]
                    ]
                ] :> Doc
            | Some globalOverview ->
                let resident: TaResidentCoverageWindow =
                    { StartObservationOrdinal = globalOverview.ResidentStartObservationOrdinal
                      ObservationCount = globalOverview.ResidentObservationCount }
                let selectionWindow =
                    Var.Create(RendererModel.globalResidentSelectionRatios globalOverview resident)
                let globalPoints = RendererModel.overviewPointsForAnchors globalOverview.Anchors
                let globalTimeline = globalOverview.Anchors |> Array.map _.EventTimeUtc
                let rangeText =
                    displayTimeZone
                    |> View.Map (fun zone ->
                        if globalTimeline.Length = 0 then
                            "range unavailable"
                        else
                            TaDisplayTimeFormatter.fullOrOriginal zone globalTimeline[0]
                            + " – "
                            + TaDisplayTimeFormatter.fullOrOriginal zone globalTimeline[globalTimeline.Length - 1])
                div [
                    Attr.Create "data-testid" "ta-global-overview-bootstrap"
                    Attr.Create "data-global-overview-source" "bootstrap"
                    Attr.Create "data-global-phase" "phase-1-actual"
                    Attr.Create "data-bootstrap-authoritative" "false"
                    attr.style "display:grid; gap:4px; min-width:0; pointer-events:none;"
                ] [
                    div [
                        Attr.Create "data-testid" "ta-global-overview-with-axis"
                        Attr.Create "data-global-overview-source" "bootstrap"
                        Attr.Create "data-bootstrap-authoritative" "false"
                        Attr.Create "data-total-observation-count" (string globalOverview.TotalObservationCount)
                        Attr.Create "data-resident-start-observation-ordinal" (string globalOverview.ResidentStartObservationOrdinal)
                        Attr.Create "data-resident-observation-count" (string globalOverview.ResidentObservationCount)
                        attr.style "min-width:0;"
                    ] [
                        div [
                            Attr.Create "data-testid" "ta-global-overview-label"
                            attr.style "display:flex; align-items:center; gap:8px; min-width:0; height:18px; color:#40536d; font-family:Consolas,monospace; font-size:10px; line-height:18px; overflow:hidden;"
                        ] [
                            strong [] [ text "GLOBAL" ]
                            span [] [
                                textView (
                                    rangeText
                                    |> View.Map (fun range ->
                                        range
                                        + " / "
                                        + string globalOverview.TotalObservationCount
                                        + " total / "
                                        + string globalOverview.ResidentObservationCount
                                        + " resident"))
                            ]
                        ]
                        globalOverviewSvgWithPalette
                            lightPlotPalette
                            globalPoints
                            selectionWindow.View
                            (fun _ -> ())
                            (fun _ _ -> ())
                            (fun _ -> ())
                        globalCalendarAxisWithPalette
                            lightPlotPalette
                            "ta-global-overview-time-axis"
                            "global-overview-bootstrap"
                            globalOverview.Anchors
                    ]
                ] :> Doc)
        |> Doc.EmbedView

    let renderGlobalOverviewBootstrapWithDisplayTimeZone
        (displayTimeZone: View<SduiDisplayTimeZone>)
        (loader: unit -> Async<TaGlobalCoverageOverview option>) =
        let overview = Var.Create(None: TaGlobalCoverageOverview option)
        async {
            try
                let! candidate = loader ()
                match candidate |> Option.map RendererModel.tryGlobalOverviewBootstrap with
                | Some(Ok accepted) -> overview.Value <- Some accepted
                | _ -> ()
            with _ -> ()
        }
        |> Async.StartImmediate
        renderGlobalOverviewBootstrapStateWithDisplayTimeZone displayTimeZone overview.View

    let renderWithViewportIntentAndBootstrapContent
        (options: TaRendererOptions)
        (callbacks: TaRendererCallbacks)
        (onProjectionCommitted: RuntimeState -> unit)
        (displayTimeZone: View<SduiDisplayTimeZone>)
        (bootstrapContent: Doc option)
        (registerHostViewportIntent: (unit -> unit) -> unit)
        (onLocalViewportIntent: unit -> unit)
        (onRowVisibility: (string -> bool -> string -> int -> (Result<unit, string> -> unit) -> unit) option)
        (runtimeState: Var<RuntimeState>) =
        ensureAxisResizeTracking ()
        let globalContent = Var.Create(bootstrapContent |> Option.defaultValue Doc.Empty)
        let mutable publishedGlobalKey: TaProjectionCommitKey option = None
        let mutable publishedGlobalSource: string option = None
        let globalImageReadOnly = Var.Create false
        let mutable bootstrapMayShow = bootstrapContent.IsSome
        let mutable hasAuthoritativeGlobal = false
        let loadingGlobalContent () =
            div [
                Attr.Create "data-testid" "ta-global-overview-loading"
                Attr.Create "data-global-phase" "awaiting-current-authority"
                attr.style "display:flex; align-items:center; gap:8px; min-width:0; height:40px; color:#40536d; font-family:Consolas,monospace; font-size:10px; line-height:18px; white-space:nowrap;"
            ] [ strong [] [ text "GLOBAL" ]; span [] [ text "Loading authoritative overview…" ] ] :> Doc
        let resetGlobalContent () =
            publishedGlobalKey <- None
            publishedGlobalSource <- None
            globalImageReadOnly.Value <- true
            globalContent.Value <-
                if bootstrapMayShow then bootstrapContent |> Option.defaultValue Doc.Empty
                else loadingGlobalContent ()
        let retainOrResetGlobalContent state =
            let currentKey = ProjectionCommitGate.key state
            let hasGlobal = RendererModel.authoritativeGlobalOverviewReady true state
            if ProjectionCommitGate.canRetainGlobalImage currentKey hasGlobal
                   (ProjectionCommitGate.globalDataSourceFingerprint state) publishedGlobalSource publishedGlobalKey then
                if not (ProjectionCommitGate.canRetainGlobalContent currentKey hasGlobal publishedGlobalKey) then
                    globalImageReadOnly.Value <- true
            else
                resetGlobalContent ()
        let mutable currentDisplayTimeZone = SduiDisplayTimeZone.Utc
        let displayTime =
            { Zone = displayTimeZone
              Current = fun () -> currentDisplayTimeZone }
        let mutable refreshDisplayTime: (unit -> unit) = ignore
        let rendererTelemetryInstanceId = nextRendererTelemetryInstanceId ()
        let currentCanvasId () = runtimeState.Value.Identity.CanvasInstanceId
        let rowHeightStates = System.Collections.Generic.Dictionary<string, Var<int>>()
        let rowHeightStateFor (row: TaRowSpec) (traces: TaTraceSpec array) =
            let key = RendererModel.rowHeightStorageKey (currentCanvasId ()) row.RowId
            match rowHeightStates.TryGetValue key with
            | true, value -> value
            | _ ->
                let value = Var.Create((RendererModel.rowHeightBounds row traces).DefaultHeight)
                rowHeightStates[key] <- value
                value
        let configuredEditorSchemas = if isNull options.EditorSchemas then [||] else options.EditorSchemas
        let editorSchemasNow () =
            let documentSchemas =
                runtimeState.Value.Document
                |> Option.map _.EditorSchemas
                |> Option.defaultValue [||]
                |> fun values -> if isNull values then [||] else values
            let schemas = if documentSchemas.Length > 0 then documentSchemas else configuredEditorSchemas
            schemas
            |> Array.filter (fun schema ->
                match DynamicEditorValidation.validateSchema DynamicEditorDefaults.limits schema with
                | Ok _ -> true
                | Error _ -> false)
        let initialEditorSchema = editorSchemasNow () |> Array.tryHead
        let selectedTemplate = Var.Create(initialEditorSchema |> Option.map _.TemplateKey |> Option.defaultValue "")
        let editorValues = Var.Create(initialEditorSchema |> Option.map RendererModel.initialEditorInputs |> Option.defaultValue [||])
        let mutable instrumentDraft = ""
        let mutable intervalDraft = ""
        let mutable fromDateDraft = ""
        let mutable toDateDraft = ""
        let mutable synchronizedDocumentKey: (RuntimeIdentity * int64) option = None
        let addKind = Var.Create "Sma"
        let addDataRef = Var.Create "series.sma"
        let addPeriod = Var.Create "20"
        let addDiPeriod = Var.Create "14"
        let addAdxPeriod = Var.Create "14"
        let addFastPeriod = Var.Create "12"
        let addSlowPeriod = Var.Create "26"
        let addSignalPeriod = Var.Create "9"
        let draftWindow = Var.Create<TaVisibleWindow option> None
        let navigatorSelectionRatiosOverride = Var.Create<Option<float * float>> None
        let navigatorBoundaryTimesOverride = Var.Create<Option<string * string>> None
        let clearNavigatorPreview () =
            navigatorSelectionRatiosOverride.Value <- None
            navigatorBoundaryTimesOverride.Value <- None
        let mutable renderedNavigatorDraft: TaVisibleWindow option = None
        let globalResidentDraft = Var.Create<TaResidentCoverageWindow option> None
        let mutable pendingGlobalResidentIntent: TaCoverageWindowIntent option = None
        let mutable pendingGlobalResidentGeneration = 0
        let mutable addRowSequence = 0
        let mutable pendingAddRowId: string option = None
        let mutable editingRowId: string option = None
        let mutable pendingEditorMutation: (RuntimeIdentity * int64 * string option * Set<string> * TaRowEditorBinding) option = None
        let mutable finishNavigatorDrag: (Event -> unit) option = None
        let mutable activeNavigatorDragMode: string option = None
        let mutable finishGlobalResidentDrag: (unit -> unit) option = None
        let mutable cancelGlobalResidentDrag: (unit -> unit) option = None
        let mutable activeGlobalResidentCursor: string option = None
        let mutable finishMainPlotDrag: (Event -> unit) option = None
        let mutable cancelMainPlotDrag: (unit -> unit) option = None
        let mutable suppressNextMainPlotClick = false
        let mutable activeNavigatorCursor: string option = None
        let mutable navigatorCursorAfterRender: string option = None
        let mutable chartRenderSequence = 0
        let mutable chartRenderReason = "initial"
        let cursorIndex = Var.Create<int option> None
        let mainPlotInteractionMode = Var.Create TaMainPlotInteractionMode.Cursor
        // Pointer intent outlives row DOM replacement while an earlier reply is applied.
        let mainPlotBoundaryPreview = Var.Create<(string * string * string) option> None
        let guideTool = Var.Create<TaChartGuideTool option> None
        let guides = Var.Create<TaChartGuide list> []
        let mutable chartStackElement: Element = null
        let mutable lastViewportDispatchKind = ""
        let mutable lastViewportDispatchTarget: int64 option = None
        let mutable lastViewportDispatchCount: int option = None
        let mutable lastViewportDispatchDeltaRatio: float option = None
        let mutable latestCursorTimestamps: string array = [||]
        let mutable latestCursorReaders: (int -> TaCursorValue option) array = [||]
        let mutable latestLegendReaders: Map<string, (int -> TaRowValuePresentation option) array> = Map.empty
        let mutable latestLegendValueReaders: Map<string, (unit -> TaRowValuePresentation option) array> = Map.empty
        let mutable latestMarkerCursorReaders: Map<string, (int -> TaMarkerCursorItem array)> = Map.empty
        let mutable cursorPanelElement: Element = null
        let mutable latestRowLegendElements: Element array = [||]
        let mutable displayedCursorIndex: int option = None
        let mutable refreshVisibleValues: (unit -> unit) = ignore
        let mutable visibleValueRefreshScheduled = false
        let mutable visibleValueSchedulerSequence = 0
        let mutable visibleValueTelemetrySequence = 0
        let mutable visibleValueTelemetryMaxTotalMs = 0.0
        let publishGlobalSchedulerTelemetry elapsedMs =
            let root = JS.Document.DocumentElement
            if not (isNull root) then
                visibleValueSchedulerSequence <- visibleValueSchedulerSequence + 1
                let previousMax =
                    match Double.TryParse(root.GetAttribute("data-visible-value-global-max-scheduler-ms")) with
                    | true, value -> value
                    | _ -> 0.0
                root.SetAttribute("data-visible-value-global-last-scheduler-ms", fixedText elapsedMs)
                root.SetAttribute("data-visible-value-global-last-instance", rendererTelemetryInstanceId)
                root.SetAttribute("data-visible-value-global-last-render-sequence", string chartRenderSequence)
                root.SetAttribute("data-visible-value-global-last-scheduler-sequence", string visibleValueSchedulerSequence)
                if elapsedMs > previousMax then
                    root.SetAttribute("data-visible-value-global-max-scheduler-ms", fixedText elapsedMs)
                    root.SetAttribute("data-visible-value-global-max-instance", rendererTelemetryInstanceId)
                    root.SetAttribute("data-visible-value-global-max-render-sequence", string chartRenderSequence)
                    root.SetAttribute("data-visible-value-global-max-scheduler-sequence", string visibleValueSchedulerSequence)
        let scheduleVisibleValueRefresh () =
            if not visibleValueRefreshScheduled then
                visibleValueRefreshScheduled <- true
                JS.RequestAnimationFrame(fun _ ->
                    let schedulerStarted = float (Date.Now())
                    visibleValueRefreshScheduled <- false
                    refreshVisibleValues ()
                    let schedulerCompleted = float (Date.Now())
                    let schedulerElapsed = schedulerCompleted - schedulerStarted
                    publishGlobalSchedulerTelemetry schedulerElapsed
                    if not (isNull chartStackElement) then
                        chartStackElement.SetAttribute("data-visible-value-scheduler-ms", fixedText schedulerElapsed)
                        chartStackElement.SetAttribute("data-visible-value-renderer-instance", rendererTelemetryInstanceId))
                |> ignore
        displayTimeZone
        |> View.Sink (fun zone ->
            currentDisplayTimeZone <- zone
            refreshDisplayTime ())
        let mutable chartWorkGeneration = 0
        let mutable dataWorkGeneration = 0
        let mutable activeRowDataStates: Var<TaPreparedRendererData> array = [||]
        let scheduleNextFrame work =
            JS.RequestAnimationFrame(fun _ -> work ()) |> ignore
        let mutable projectionCommitGate = ProjectionCommitGate.initial
        let mutable mountedGlobalOverview: (TaProjectionCommitKey * Element) option = None
        let mutable mountedResidentOverview: (TaProjectionCommitKey * Element) option = None
        let mutable completedRowsAwaitingMount: (int * RuntimeState) option = None
        let mutable projectionFrameScheduled = false
        let connectedMountKey (mounted: (TaProjectionCommitKey * Element) option) =
            mounted |> Option.bind (fun (key, element) -> if element.IsConnected then Some key else None)
        let mutable projectionPendingGeneration = 0
        let mutable projectionPendingAtMs = 0.0
        let beginProjection state =
            completedRowsAwaitingMount <- None
            let nextGate, generation = ProjectionCommitGate.beginCandidate state projectionCommitGate
            projectionCommitGate <- nextGate
            projectionPendingGeneration <- generation
            projectionPendingAtMs <- float (Date.Now())
            let root = JS.Document.DocumentElement
            if not (isNull root) then
                root.SetAttribute("data-renderer-projection-pending-generation", string generation)
                root.SetAttribute("data-renderer-projection-pending-at-ms", string projectionPendingAtMs)
                root.SetAttribute("data-renderer-projection-pending-transport-sequence", string state.LastTransportSequence)
                match Double.TryParse(root.GetAttribute("data-runtime-body-received-at-ms")) with
                | true, receivedAtMs ->
                    root.SetAttribute("data-renderer-body-to-pending-ms", string (projectionPendingAtMs - receivedAtMs))
                | _ -> ()
            generation
        let pendingProjectionFor state =
            ProjectionCommitGate.pendingGenerationFor state projectionCommitGate
        let mutable settleCommittedViewportDraft = ignore
        let requestProjectionCommit () =
            if not projectionFrameScheduled && completedRowsAwaitingMount.IsSome then
                projectionFrameScheduled <- true
                scheduleNextFrame (fun () ->
                    projectionFrameScheduled <- false
                    match completedRowsAwaitingMount with
                    | Some(generation, state)
                        when pendingProjectionFor state = Some generation
                             && ProjectionCommitGate.sameProjectionState runtimeState.Value state ->
                        let ready =
                            ProjectionCommitGate.mountedOverviewsReady
                                (RendererModel.authoritativeGlobalOverviewReady true state
                                 || (publishedGlobalKey.IsSome && globalImageReadOnly.Value))
                                (ProjectionCommitGate.key state)
                                (connectedMountKey mountedGlobalOverview)
                                (connectedMountKey mountedResidentOverview)
                        if ready then
                            completedRowsAwaitingMount <- None
                            let nextGate, committed =
                                ProjectionCommitGate.tryCommit runtimeState.Value generation state projectionCommitGate
                            projectionCommitGate <- nextGate
                            committed
                            |> Option.iter (fun committedState ->
                                let committedAtMs = float (Date.Now())
                                let root = JS.Document.DocumentElement
                                if not (isNull root) then
                                    root.SetAttribute("data-renderer-projection-committed-generation", string generation)
                                    root.SetAttribute("data-renderer-projection-committed-at-ms", string committedAtMs)
                                    root.SetAttribute("data-renderer-global-mounted-data-revision", connectedMountKey mountedGlobalOverview |> Option.map (fun key -> string key.DataRevision) |> Option.defaultValue "")
                                    root.SetAttribute("data-renderer-resident-mounted-data-revision", connectedMountKey mountedResidentOverview |> Option.map (fun key -> string key.DataRevision) |> Option.defaultValue "")
                                    if generation = projectionPendingGeneration then
                                        root.SetAttribute("data-renderer-pending-to-commit-ms", string (committedAtMs - projectionPendingAtMs))
                                onProjectionCommitted committedState
                                settleCommittedViewportDraft ())
                    | _ -> completedRowsAwaitingMount <- None)
        let completeProjection generation state =
            if pendingProjectionFor state = Some generation then
                completedRowsAwaitingMount <- Some(generation, state)
                requestProjectionCommit ()
        let recordGlobalMount (state: RuntimeState) (element: Element) =
            if element.IsConnected && ProjectionCommitGate.sameProjectionState runtimeState.Value state then
                mountedGlobalOverview <- Some(ProjectionCommitGate.key state, element)
                requestProjectionCommit ()
        let recordResidentMount (state: RuntimeState) (element: Element) =
            if element.IsConnected && ProjectionCommitGate.sameProjectionState runtimeState.Value state then
                mountedResidentOverview <- Some(ProjectionCommitGate.key state, element)
                requestProjectionCommit ()
        let scheduleRowDataRefresh projectionCandidateGeneration candidateState prepared =
            dataWorkGeneration <- dataWorkGeneration + 1
            let generation = dataWorkGeneration
            let targets = activeRowDataStates
            let scheduleRowWork =
                RendererModel.createBudgetedWorkScheduler
                    RendererModel.ScheduledWorkBudgetMilliseconds
                    RendererModel.ScheduledWorkMaximumCount
                    requestBrowserWorkTurn
                    (fun () -> float (Date.Now()))
                    ignore
            let rec update index =
                if generation = dataWorkGeneration then
                    if index < targets.Length then
                        scheduleRowWork (fun () ->
                            if generation = dataWorkGeneration then
                                targets[index].Value <- prepared
                                update (index + 1))
                    else
                        completeProjection projectionCandidateGeneration candidateState
            update 0
        let mutable pendingCursorIndex: int option option = None
        let mutable cursorFrameScheduled = false
        let mutable pendingCursorRequestedAtMs = 0.0
        let mutable cursorRenderLatencySequence = 0
        let crossScaleSummaryOpen = Var.Create false
        let uiState =
            Var.Create
                { Window = { StartIndex = 0; Count = options.DefaultVisibleBars }
                  FollowLatest = true
                  HiddenRows = Set.empty
                  HiddenTraces = Set.empty
                  RemovedTraces = Set.empty
                  AddRowOpen = false
                  CursorIndex = None
                  PendingActionId = None
                  Feedback = "" }
        let sameChartUiState (left: TaRendererUiState) (right: TaRendererUiState) =
            left.Window = right.Window
            && left.FollowLatest = right.FollowLatest
            && left.HiddenRows = right.HiddenRows
            && left.HiddenTraces = right.HiddenTraces
            && left.RemovedTraces = right.RemovedTraces
        let chartUiState = Var.Create uiState.Value
        let mutable pendingViewportChartState: TaRendererUiState option = None
        let mutable viewportChartFrameScheduled = false
        let scheduleViewportChartState next =
            pendingViewportChartState <- Some next
            if not viewportChartFrameScheduled then
                viewportChartFrameScheduled <- true
                // Keep the lightweight controls/navigator responsive for one paint before
                // rebuilding the chart stack for the committed viewport.
                JS.RequestAnimationFrame(fun _ ->
                    JS.RequestAnimationFrame(fun _ ->
                        viewportChartFrameScheduled <- false
                        match pendingViewportChartState with
                        | Some pending ->
                            pendingViewportChartState <- None
                            if not (sameChartUiState chartUiState.Value pending) then
                                chartRenderReason <- "viewport"
                                chartUiState.Value <- pending
                        | None -> ())
                    |> ignore)
                |> ignore
        let setViewportUiState next =
            uiState.Value <- next
            if not (sameChartUiState chartUiState.Value next) then
                scheduleViewportChartState next
        let setUiState next =
            let previousChartState = chartUiState.Value
            uiState.Value <- next
            match pendingViewportChartState with
            | Some pending when sameChartUiState pending next ->
                pendingViewportChartState <- Some next
            | _ ->
                pendingViewportChartState <- None
                if not (sameChartUiState previousChartState next) then
                    chartRenderReason <- "ui-state"
                    chartUiState.Value <- next
        let mutable defaultViewportAppliedToCanvas: string option = None
        let maximumVisibleBarsFor document =
            RendererModel.documentMaximumVisibleBars options.MaximumVisibleBars document.DefaultView

        let readLoadedCoverage = RendererModel.createLoadedCoverageReader ()

        let coverageIdentity (state: RuntimeState) (document: TaWorkspaceDocument) =
            readLoadedCoverage document.DefaultView state.Data
            |> Option.map _.CoverageIdentity

        let viewportScopeKey (state: RuntimeState) (document: TaWorkspaceDocument) =
            let canvasKey = canvasIdText state.Identity.CanvasInstanceId
            RendererModel.viewportScopeKey canvasKey (coverageIdentity state document) document.DefaultView

        let guideScope (state: RuntimeState) =
            state.Document
            |> Option.map _.DefaultView
            |> Option.defaultValue Map.empty
            |> RendererModel.chartGuideScope state.Identity

        let coverageProjection (state: RuntimeState) =
            state.Document
            |> Option.bind (fun document -> readLoadedCoverage document.DefaultView state.Data)

        let applyDocumentDefaultViewport (state: RuntimeState) prepared =
            match state.Document with
            | None -> ()
            | Some document ->
                let scopeKey = viewportScopeKey state document
                if defaultViewportAppliedToCanvas <> Some scopeKey then
                    let total = RendererModel.referenceTimelineForDocumentPrepared document prepared |> Array.length
                    if total > 0 then
                        let maximumVisibleBars = maximumVisibleBarsFor document
                        let window =
                            RendererModel.initialViewportWindowForCoverage
                                options.MinimumVisibleBars
                                options.DefaultVisibleBars
                                maximumVisibleBars
                                total
                                document.DefaultView
                                (coverageProjection state)
                        setUiState (applyResolvedViewportWindow total window uiState.Value)
                        cursorIndex.Value <- None
                        defaultViewportAppliedToCanvas <- Some scopeKey
        let mutable actionSequence = 0
        let mutable querySelectionGeneration = 0
        let mutable queryInFlight = false
        let mutable queuedQuery: (TaQueryChange * int) option = None
        let mutable pendingBoundaryPan: TaPendingBoundaryPan option = None
        let mutable viewportIntentGeneration = 0
        let beginLocalViewportIntent () =
            viewportIntentGeneration <- viewportIntentGeneration + 1
            onLocalViewportIntent ()
        let mutable pendingEventRangeSettlement: TaPendingEventRangeSettlement option = None
        let mutable retainedMainPlotCoverage: RuntimeState option = None
        let mutable pendingQueryViewportSettlement: TaPendingQueryViewportSettlement option = None
        let mutable queryViewportSettlementDiagnostics =
            { Pending = false
              Outcome = "idle"
              IntentGeneration = None
              LatestGeneration = None
              BaselineDataRevision = None
              BaselineQueryGeneration = None
              CurrentDataRevision = None
              CurrentQueryGeneration = None
              Selection = None
              Applied = None }
        let publishQueryViewportSettlementDiagnostics (root: Element) =
            if not (isNull root) then
                let optionalText value = value |> Option.map string |> Option.defaultValue ""
                root.SetAttribute("data-query-viewport-settlement-pending", if queryViewportSettlementDiagnostics.Pending then "true" else "false")
                root.SetAttribute("data-query-viewport-settlement-outcome", queryViewportSettlementDiagnostics.Outcome)
                root.SetAttribute("data-query-viewport-settlement-intent-generation", optionalText queryViewportSettlementDiagnostics.IntentGeneration)
                root.SetAttribute("data-query-viewport-settlement-latest-generation", optionalText queryViewportSettlementDiagnostics.LatestGeneration)
                root.SetAttribute("data-query-viewport-settlement-baseline-data-revision", optionalText queryViewportSettlementDiagnostics.BaselineDataRevision)
                root.SetAttribute("data-query-viewport-settlement-baseline-query-generation", optionalText queryViewportSettlementDiagnostics.BaselineQueryGeneration)
                root.SetAttribute("data-query-viewport-settlement-current-data-revision", optionalText queryViewportSettlementDiagnostics.CurrentDataRevision)
                root.SetAttribute("data-query-viewport-settlement-current-query-generation", optionalText queryViewportSettlementDiagnostics.CurrentQueryGeneration)
                root.SetAttribute("data-query-viewport-settlement-selection-start", queryViewportSettlementDiagnostics.Selection |> Option.map (fun window -> string window.StartIndex) |> Option.defaultValue "")
                root.SetAttribute("data-query-viewport-settlement-selection-count", queryViewportSettlementDiagnostics.Selection |> Option.map (fun window -> string window.Count) |> Option.defaultValue "")
                root.SetAttribute("data-query-viewport-settlement-applied-start", queryViewportSettlementDiagnostics.Applied |> Option.map (fun window -> string window.StartIndex) |> Option.defaultValue "")
                root.SetAttribute("data-query-viewport-settlement-applied-count", queryViewportSettlementDiagnostics.Applied |> Option.map (fun window -> string window.Count) |> Option.defaultValue "")
        let setQueryViewportSettlementDiagnostics diagnostics =
            queryViewportSettlementDiagnostics <- diagnostics
            publishQueryViewportSettlementDiagnostics chartStackElement
        let residentNavigatorAuthority = Var.Create<TaResidentNavigatorAuthority option> None
        let mutable queuedViewportIntent: TaQueuedViewportIntent option = None
        let mutable flushQueuedViewportIntent = ignore
        let mutable dispatchAdjacentCoverage = fun (_: PulseTrade.Comm.Spa.Dynamic.Renderer.TaCoverageDirection) (_: int) -> ()
        let mutable dispatchNavigatorAdjacentCoverage =
            fun (_: PulseTrade.Comm.Spa.Dynamic.Renderer.TaCoverageDirection) (_: int) (_: int) (_: string) -> ()
        let mutable dispatchCoverageWindow = fun (_: int64) (_: int) (_: string) -> ()
        let mutable settlePendingCoverageProjection = fun () -> false
        let mutable settlePendingEventRangeProjection = fun () -> false
        registerHostViewportIntent (fun () ->
            // Focus-start is synchronous with the user's click, independent of
            // reactive rendering and HTTP completion order. Keep the old chart.
            viewportIntentGeneration <- viewportIntentGeneration + 1
            cancelGlobalResidentDrag |> Option.iter (fun cancel -> cancel ())
            cancelMainPlotDrag |> Option.iter (fun cancel -> cancel ())
            pendingBoundaryPan <- None
            pendingEventRangeSettlement <- None
            pendingQueryViewportSettlement <- None
            pendingGlobalResidentIntent <- None
            globalResidentDraft.Value <- None
            queuedViewportIntent <- None
            residentNavigatorAuthority.Value <- None
            draftWindow.Value <- None
            clearNavigatorPreview ())
        let preparedRowsReady = Var.Create false
        let viewportDataReady = Var.Create false
        let commandsDisabledView =
            View.Map2
                (fun (state: RuntimeState) ui -> state.Document.IsNone || remoteDisabled state.Poll || ui.PendingActionId.IsSome)
                runtimeState.View
                uiState.View
        let commandsDisabledNow () =
            runtimeState.Value.Document.IsNone || remoteDisabled runtimeState.Value.Poll || uiState.Value.PendingActionId.IsSome
        let visibleRangeActionAllowed (state: RuntimeState) =
            state.Document
            |> Option.map _.AllowedActions
            |> Option.defaultValue [||]
            |> Array.contains "visible-range-changed"
        let viewportCommandsDisabledView =
            View.Map2
                (fun disabled ready -> disabled || not ready)
                (runtimeState.View |> View.Map (fun state -> localViewportDisabled state.Poll))
                viewportDataReady.View
        let viewportCommandsDisabledNow () =
            not viewportDataReady.Value
            || localViewportDisabled runtimeState.Value.Poll
        let committedCoverageReady () =
            let current = ProjectionCommitGate.key runtimeState.Value
            pendingEventRangeSettlement.IsNone
            && (projectionCommitGate.LastCommitted
                |> Option.exists (fun committed ->
                    committed.Identity = current.Identity
                    && committed.CoverageIdentity = current.CoverageIdentity
                    && committed.CoverageRevision = current.CoverageRevision
                    && committed.QueryGeneration = current.QueryGeneration))
        let viewportDispatchReady () =
            committedCoverageReady ()
            || (pendingEventRangeSettlement.IsNone
                && (retainedMainPlotCoverage
                    |> Option.exists (fun prepared -> ProjectionCommitGate.sameProjectionState prepared runtimeState.Value)))
        let publishViewportDispatchDiagnostics (root: Element) =
            if not (isNull root) then
                root.SetAttribute("data-viewport-dispatch-kind", lastViewportDispatchKind)
                root.SetAttribute("data-viewport-dispatch-target", lastViewportDispatchTarget |> Option.map string |> Option.defaultValue "")
                root.SetAttribute("data-viewport-dispatch-count", lastViewportDispatchCount |> Option.map string |> Option.defaultValue "")
                root.SetAttribute("data-viewport-dispatch-delta-ratio", lastViewportDispatchDeltaRatio |> Option.map fixedText |> Option.defaultValue "")
                root.SetAttribute("data-viewport-dispatch-pending-action", uiState.Value.PendingActionId |> Option.defaultValue "")
                root.SetAttribute("data-viewport-dispatch-pending-boundary", pendingBoundaryPan |> Option.bind _.TargetStartObservationOrdinal |> Option.map string |> Option.defaultValue "")
                root.SetAttribute("data-viewport-dispatch-committed-ready", string (committedCoverageReady ()))
                root.SetAttribute("data-viewport-dispatch-ready", string (viewportDispatchReady ()))
                root.SetAttribute("data-viewport-dispatch-poll", pollText runtimeState.Value.Poll)
        let recordViewportDispatch kind target count deltaRatio =
            lastViewportDispatchKind <- kind
            lastViewportDispatchTarget <- target
            lastViewportDispatchCount <- count
            lastViewportDispatchDeltaRatio <- deltaRatio
            publishViewportDispatchDiagnostics chartStackElement
        let rejectNavigatorDraft feedback =
            draftWindow.Value <- None
            clearNavigatorPreview ()
            setUiState { uiState.Value with Feedback = feedback }
        let settleVisibleRangeDraft () =
            if finishNavigatorDrag.IsNone && pendingBoundaryPan.IsNone && committedCoverageReady () then
                draftWindow.Value <-
                    RendererModel.optimisticViewportAfterActionSettlement
                        queuedViewportIntent.IsSome
                        draftWindow.Value
                if queuedViewportIntent.IsNone && pendingEventRangeSettlement.IsNone then
                    clearNavigatorPreview ()
        draftWindow.View
        |> View.Sink (fun draft ->
            if RendererModel.navigatorPreviewCanClear draft.IsSome finishNavigatorDrag.IsSome pendingBoundaryPan.IsSome pendingEventRangeSettlement.IsSome queuedViewportIntent.IsSome then
                clearNavigatorPreview ())
        settleCommittedViewportDraft <- fun () ->
            if uiState.Value.PendingActionId.IsNone then
                settleVisibleRangeDraft ()
            scheduleNextFrame flushQueuedViewportIntent
        let startActionWithFeedback action successText onAccepted onRejected afterSettled =
            actionSequence <- actionSequence + 1
            let request =
                { RequestId = canvasIdText (currentCanvasId ()) + ":ui:" + string actionSequence
                  ExpectedDocumentRevision = Some runtimeState.Value.DocumentRevision
                  Action = action }
            submit
                callbacks
                uiState
                runtimeState.Value.DocumentRevision
                request
                successText
                onAccepted
                onRejected
                (fun () ->
                    flushViewportIntentAfterActionSettled
                        afterSettled
                        flushQueuedViewportIntent
                        scheduleNextFrame)
        let startActionWith action successText onAccepted onRejected =
            startActionWithFeedback action successText (fun () -> onAccepted (); None) onRejected ignore
        let startAction action successText onAccepted =
            startActionWith action successText onAccepted ignore
        let pendingEventRangeSettlementForAction action =
            pendingEventRangeForAction
                (coverageProjection runtimeState.Value)
                uiState.Value.Window.Count
                viewportIntentGeneration
                action
        let pendingEventRangeMatchesDocument (document: TaWorkspaceDocument) =
            match pendingEventRangeSettlement with
            | Some pending -> document.BaseRowId = Some pending.BaseRowId
            | None -> false
        let startVisibleRangeAction action =
            let actionIntentGeneration = viewportIntentGeneration
            pendingEventRangeSettlement <- pendingEventRangeSettlementForAction action
            let ownsPending () =
                pendingEventRangeSettlement
                |> Option.exists (fun pending -> pending.ViewportIntentGeneration = actionIntentGeneration)
            startActionWithFeedback
                action
                "Visible range synchronized."
                (fun () -> None)
                (fun () ->
                    if ownsPending () then
                        pendingEventRangeSettlement <- None
                    if actionIntentGeneration = viewportIntentGeneration then
                        settleVisibleRangeDraft ())
                (fun () ->
                    if ownsPending () then settlePendingEventRangeProjection () |> ignore
                    if actionIntentGeneration = viewportIntentGeneration && pendingEventRangeSettlement.IsNone then
                        settleVisibleRangeDraft ())
        let startCoverageWindowAction action pending successText =
            let actionIntentGeneration = viewportIntentGeneration
            pendingBoundaryPan <- Some pending
            let ownsPending () =
                pendingBoundaryPan |> Option.exists (fun current -> obj.ReferenceEquals(current, pending))
            startActionWithFeedback
                action
                successText
                (fun () -> None)
                (fun () ->
                    if ownsPending () then
                        pendingBoundaryPan <- None
                    if actionIntentGeneration = viewportIntentGeneration then
                        settleVisibleRangeDraft ())
                (fun () ->
                    if ownsPending () then
                        if actionIntentGeneration = viewportIntentGeneration then settlePendingCoverageProjection () |> ignore
                        else pendingBoundaryPan <- None
                    if actionIntentGeneration = viewportIntentGeneration && pendingBoundaryPan.IsNone then
                        settleVisibleRangeDraft ())
        let sendOrQueueVisibleRangeAction action =
            let projection = coverageProjection runtimeState.Value
            let identity = projection |> Option.map _.CoverageIdentity
            // A reply can replace coverage between pointerdown and pointerup even
            // when there is no longer an in-flight request at dispatch time.
            match RendererModel.tryRefreshQueuedEventRangeAction identity projection action with
            | Some refreshed ->
                if uiState.Value.PendingActionId.IsSome || pendingBoundaryPan.IsSome || not (viewportDispatchReady ()) || remoteDisabled runtimeState.Value.Poll then
                    queuedViewportIntent <- Some(TaQueuedViewportIntent.LocalRange(refreshed, identity))
                else
                    startVisibleRangeAction refreshed
            | None -> rejectNavigatorDraft "Captured event-range authority is unavailable."
        let sendOrQueuePreparedCoverageAction action pending successText =
            if uiState.Value.PendingActionId.IsSome || pendingBoundaryPan.IsSome || not (committedCoverageReady ()) || remoteDisabled runtimeState.Value.Poll then
                let identity = coverageProjection runtimeState.Value |> Option.map _.CoverageIdentity
                queuedViewportIntent <- Some(TaQueuedViewportIntent.PreparedCoverage(action, pending, identity, successText))
                setUiState {uiState.Value with Feedback="Coverage navigation queued."}
            else startCoverageWindowAction action pending successText
        let sendOrQueueCoverageWindowAction targetStart targetCount successText =
            beginLocalViewportIntent ()
            recordViewportDispatch "coverage-window" (Some targetStart) (Some targetCount) None
            if uiState.Value.PendingActionId.IsSome || pendingBoundaryPan.IsSome || not (committedCoverageReady ()) || remoteDisabled runtimeState.Value.Poll then
                queuedViewportIntent <- Some(TaQueuedViewportIntent.CoverageWindow(targetStart, targetCount, successText))
                setUiState { uiState.Value with Feedback = "Loaded coverage request queued." }
            else
                dispatchCoverageWindow targetStart targetCount successText
        let sendOrQueueNavigatorAdjacentCoverage direction delta observationCount successText =
            beginLocalViewportIntent ()
            recordViewportDispatch "navigator-adjacent" None (Some observationCount) None
            dispatchNavigatorAdjacentCoverage direction delta observationCount successText
        flushQueuedViewportIntent <- fun () ->
            match queuedViewportIntent with
            | Some intent when uiState.Value.PendingActionId.IsNone && pendingBoundaryPan.IsNone && viewportDispatchReady () && not (remoteDisabled runtimeState.Value.Poll) ->
                queuedViewportIntent <- None
                match intent with
                | TaQueuedViewportIntent.PreparedCoverage(action, pending, capturedIdentity, successText) ->
                    let sameRow =
                        match action, runtimeState.Value.Document with
                        | SduiAction.VisibleRangeChanged(_, change), Some document -> document.BaseRowId=Some change.BaseRowId
                        | _ -> false
                    if sameRow then
                        match refreshPreparedCoverageAction capturedIdentity (coverageProjection runtimeState.Value) action pending with
                        | Some(refreshed, refreshedPending) -> startCoverageWindowAction refreshed refreshedPending successText
                        | None -> rejectNavigatorDraft "Queued coverage authority changed before dispatch."
                    else rejectNavigatorDraft "Queued coverage base row changed before dispatch."
                | TaQueuedViewportIntent.LocalRange(action, capturedIdentity) ->
                    match RendererModel.tryRefreshQueuedEventRangeAction capturedIdentity (coverageProjection runtimeState.Value) action with
                    | Some refreshed -> startVisibleRangeAction refreshed
                    | None -> rejectNavigatorDraft "Queued event-range authority changed before dispatch."
                | TaQueuedViewportIntent.AdjacentCoverage(direction, delta) ->
                    dispatchAdjacentCoverage direction delta
                | TaQueuedViewportIntent.NavigatorAdjacentCoverage(direction, delta, observationCount, successText) ->
                    dispatchNavigatorAdjacentCoverage direction delta observationCount successText
                | TaQueuedViewportIntent.CoverageWindow(targetStart, targetCount, successText) ->
                    dispatchCoverageWindow targetStart targetCount successText
            | _ -> ()

        View.Map2
            (fun state ui -> state.Poll, ui.PendingActionId)
            runtimeState.View
            uiState.View
        |> View.Sink (fun _ ->
            publishViewportDispatchDiagnostics chartStackElement
            flushViewportIntentNowAndAfterFrame
                flushQueuedViewportIntent
                scheduleNextFrame)

        let initialPreparedData =
            { RawData = Map.empty
              ResolvedAxes = Map.empty
              ResolvedSeries = Map.empty }
        let chartCommittedFrame = Var.Create(runtimeState.Value, initialPreparedData)
        let mutable latestPreparedData = initialPreparedData
        let shellPreparedFrame = Var.Create(runtimeState.Value, initialPreparedData)
        let navigatorGestureFrame =
            Var.Create<Option<RuntimeState * TaWorkspaceDocument * TaPreparedRendererData * TaLoadedCoverageProjection option>> None
        let mutable navigatorGestureFramePublicationSequence = 0
        let publishNavigatorGestureTelemetry
            phase
            publicationSequence
            (state: RuntimeState)
            (document: TaWorkspaceDocument)
            (prepared: TaPreparedRendererData)
            (projection: TaLoadedCoverageProjection option)
            =
            let root = JS.Document.DocumentElement
            if not (isNull root) then
                let documentSource = if state.Document.IsSome then "frame" else "cached"
                let stateCoverageStatus = navigatorCoverageTelemetryStatus document.DefaultView state.Data
                let preparedCoverageStatus = navigatorCoverageTelemetryStatus document.DefaultView prepared.RawData
                let projectionStatus = if projection.IsSome then "some" else "none"
                let attributes =
                    [| "event", phase
                       "instance", rendererTelemetryInstanceId
                       "publication-sequence", string publicationSequence
                       "document-source", documentSource
                       "state-data-count", string state.Data.Count
                       "prepared-data-count", string prepared.RawData.Count
                       "state-coverage", stateCoverageStatus
                       "prepared-coverage", preparedCoverageStatus
                       "projection", projectionStatus
                       "document-revision", string state.DocumentRevision
                       "data-revision", string state.DataRevision
                       "transport-sequence", string state.LastTransportSequence |]
                for name, value in attributes do
                    root.SetAttribute("data-renderer-navigator-frame-" + name, value)
                let traceEntry =
                    attributes
                    |> Array.map (fun (name, value) -> name + "=" + value)
                    |> String.concat ","
                let traceAttribute = "data-renderer-navigator-frame-trace"
                root.SetAttribute(
                    traceAttribute,
                    appendBoundedNavigatorTrace 12 (root.GetAttribute(traceAttribute)) traceEntry)
        let mutable preparedDataReady = false
        let preparationPending = Var.Create true
        let initialGlobalPhase = Var.Create true
        let mutable preparationGeneration = 0
        let createPreparationSchedule generation workBudget =
            let publish metrics =
                if generation = preparationGeneration then
                    let root = JS.Document.DocumentElement
                    if not (isNull root) then
                        root.SetAttribute("data-renderer-prepare-generation", string generation)
                        root.SetAttribute("data-renderer-prepare-instance", rendererTelemetryInstanceId)
                        publishWorkSchedulingMetrics "data-renderer-prepare" root metrics
            publish RendererModel.emptyWorkSchedulingMetrics
            let schedule =
                RendererModel.createBudgetedWorkScheduler
                    workBudget
                    RendererModel.ScheduledWorkMaximumCount
                    requestBrowserWorkTurn
                    (fun () -> float (Date.Now()))
                    publish
            fun work -> schedule (fun () -> if generation = preparationGeneration then work ())
        let mutable observedChartTopology = chartTopologySignaturePrepared runtimeState.Value initialPreparedData
        let mutable observedDataState = runtimeState.Value

        let settlePendingEventRangeProjectionFor (next: RuntimeState) nextPreparedData =
            match pendingEventRangeSettlement, next.Document with
            | Some pending, Some document when document.BaseRowId = Some pending.BaseRowId ->
                match readLoadedCoverage document.DefaultView next.Data with
                | Some projection ->
                    let timeline = RendererModel.referenceTimelineForDocumentPrepared document nextPreparedData
                    let completed, window, rejected =
                        (if pending.Purpose = TaCoverageWindowPurpose.MainPlotPan then
                            RendererModel.mainPlotEventRangeProjectionSettlement
                                options.MinimumVisibleBars
                                (maximumVisibleBarsFor document)
                                timeline
                                pending.StartEventTimeUtc
                                pending.ObservationCount
                                pending.QueryGeneration
                                uiState.Value.PendingActionId.IsSome
                                projection
                         else
                            RendererModel.navigatorEventRangeProjectionSettlement
                                (maximumVisibleBarsFor document)
                                timeline.Length
                                pending.Purpose
                                pending.ObservationCount
                                pending.QueryGeneration
                                uiState.Value.PendingActionId.IsSome
                                projection)
                        |> RendererModel.eventRangeSettlementEffects pending.ViewportIntentGeneration viewportIntentGeneration
                    if completed then
                        pendingEventRangeSettlement <- None
                        if pending.ViewportIntentGeneration = viewportIntentGeneration && finishNavigatorDrag.IsNone && queuedViewportIntent.IsNone then
                            clearNavigatorPreview ()
                    window |> Option.iter (fun window ->
                        let followLatest = window.StartIndex = RendererModel.viewportMaximumStart timeline.Length window
                        setUiState
                            { uiState.Value with
                                Window = window
                                FollowLatest = followLatest
                                CursorIndex = None }
                        cursorIndex.Value <- None)
                    if rejected then
                        draftWindow.Value <- None
                        setUiState
                            { uiState.Value with
                                Feedback = "Accepted event-range frame does not contain the requested event-time viewport." }
                    completed
                | None -> false
            | _ -> false

        settlePendingEventRangeProjection <- fun () ->
            let committedState, committedPreparedData = chartCommittedFrame.Value
            settlePendingEventRangeProjectionFor committedState committedPreparedData

        let settlePendingQueryViewportFor (next: RuntimeState) nextPreparedData =
            let updateDiagnostics outcome pending currentQueryGeneration selection applied =
                setQueryViewportSettlementDiagnostics
                    { queryViewportSettlementDiagnostics with
                        Pending = pending
                        Outcome = outcome
                        LatestGeneration = Some querySelectionGeneration
                        CurrentDataRevision = Some next.DataRevision
                        CurrentQueryGeneration = currentQueryGeneration
                        Selection = selection
                        Applied = applied }
            match pendingQueryViewportSettlement with
            | None -> None
            | Some pending when pending.IntentGeneration <> querySelectionGeneration ->
                pendingQueryViewportSettlement <- None
                updateDiagnostics
                    "superseded"
                    false
                    (coverageProjection next |> Option.map _.QueryGeneration)
                    None
                    None
                Some(Some "A newer query superseded this response; the current viewport was preserved.")
            | Some pending ->
                match next.Document, coverageProjection next with
                | Some document, Some projection ->
                    match
                        RendererModel.acceptedQueryViewportSettlement
                            querySelectionGeneration
                            pending.IntentGeneration
                            pending.BaselineDataRevision
                            pending.BaselineQueryGeneration
                            next.DataRevision
                            projection.QueryGeneration
                            pending.Query
                            document
                            next.Data
                    with
                    | TaAcceptedQueryViewportSettlement.AwaitAuthoritativeFrame ->
                        updateDiagnostics "await-authoritative-frame" true (Some projection.QueryGeneration) None None
                        None
                    | TaAcceptedQueryViewportSettlement.Settled selection ->
                        pendingQueryViewportSettlement <- None
                        match selection with
                        | TaQueryViewportSelection.NotRequested ->
                            updateDiagnostics "not-requested" false (Some projection.QueryGeneration) None None
                            Some None
                        | TaQueryViewportSelection.Selected window ->
                            let total = RendererModel.referenceTimelineForDocumentPrepared document nextPreparedData |> Array.length
                            let bounded =
                                RendererModel.resolveWindow
                                    options.MinimumVisibleBars
                                    (maximumVisibleBarsFor document)
                                    total
                                    false
                                    window
                            setUiState
                                { uiState.Value with
                                    Window = bounded
                                    FollowLatest = false
                                    CursorIndex = None }
                            cursorIndex.Value <- None
                            defaultViewportAppliedToCanvas <- Some(viewportScopeKey next document)
                            updateDiagnostics "selected-applied" false (Some projection.QueryGeneration) (Some window) (Some bounded)
                            Some None
                        | TaQueryViewportSelection.NoIntersection ->
                            updateDiagnostics "no-intersection" false (Some projection.QueryGeneration) None None
                            Some(Some "Query accepted, but the requested range has no loaded observations; the current viewport was preserved.")
                        | TaQueryViewportSelection.Invalid reason ->
                            updateDiagnostics "invalid" false (Some projection.QueryGeneration) None None
                            Some(Some reason)
                        | TaQueryViewportSelection.Stale ->
                            updateDiagnostics "stale" false (Some projection.QueryGeneration) None None
                            Some(Some "A newer query superseded this response; the current viewport was preserved.")
                | _ ->
                    updateDiagnostics "await-document-or-projection" true None None None
                    None

        let publishPendingQueryViewportFeedback result =
            result
            |> Option.bind id
            |> Option.iter (fun feedback ->
                setUiState { uiState.Value with Feedback = feedback })

        let pendingNavigationMatchesNextDocument (state: RuntimeState) (document: TaWorkspaceDocument) =
            let committedState, _ = chartCommittedFrame.Value
            let sameAuthorityAndRow =
                committedState.Identity = state.Identity
                && (committedState.Document
                    |> Option.exists (fun previous ->
                        previous.BaseRowId = document.BaseRowId
                        && coverageIdentity committedState previous = coverageIdentity state document))
            queuedLocalRangeMatchesDocument (coverageIdentity state document) document.BaseRowId queuedViewportIntent
            || pendingCoverageOwnsViewportScope sameAuthorityAndRow
                (pendingBoundaryPan.IsSome || pendingGlobalResidentIntent.IsSome) queuedViewportIntent

        let acceptPreparedDataCore refreshRows (next: RuntimeState) nextPreparedData =
            let committedState, _ = chartCommittedFrame.Value
            let queuedMainPlotRange =
                match queuedViewportIntent with
                | Some(TaQueuedViewportIntent.LocalRange(action, _)) ->
                    pendingEventRangeForAction (coverageProjection next) uiState.Value.Window.Count viewportIntentGeneration action
                | _ -> None
                |> Option.filter (fun pending ->
                    pending.Purpose = TaCoverageWindowPurpose.MainPlotPan
                    && pending.ViewportIntentGeneration = viewportIntentGeneration)
            let latestMainPlotRange =
                queuedMainPlotRange
                |> Option.orElseWith (fun () ->
                    pendingEventRangeSettlement
                    |> Option.filter (fun pending ->
                        pending.Purpose = TaCoverageWindowPurpose.MainPlotPan
                        && pending.ViewportIntentGeneration = viewportIntentGeneration))
            let latestMainPlotWindow =
                match latestMainPlotRange, next.Document with
                | Some pending, Some document when document.BaseRowId = Some pending.BaseRowId ->
                    RendererModel.tryMainPlotWindowAtEventTime
                        (RendererModel.referenceTimelineForDocumentPrepared document nextPreparedData)
                        pending.StartEventTimeUtc pending.ObservationCount
                | _ -> None
            let nextChartTopology = chartTopologySignaturePrepared next nextPreparedData
            let viewportScopeChanged =
                next.Document
                |> Option.map (fun document -> defaultViewportAppliedToCanvas <> Some(viewportScopeKey next document))
                |> Option.defaultValue false
            let pendingEventRangeMatchesNextDocument =
                next.Document |> Option.exists pendingEventRangeMatchesDocument
            let pendingNavigationMatches =
                next.Document |> Option.exists (pendingNavigationMatchesNextDocument next)
            let retainMainPlotFrame =
                latestMainPlotWindow.IsNone
                && (pendingNavigationMatches || pendingEventRangeMatchesNextDocument)
                && (latestMainPlotRange |> Option.exists (fun pending ->
                    queuedMainPlotRange.IsSome
                    || (retainedMainPlotCoverage.IsSome
                        && (coverageProjection next |> Option.exists (fun projection -> projection.QueryGeneration < pending.QueryGeneration)))))
            let eventRangeSettlementConsumed =
                if viewportScopeChanged && not pendingEventRangeMatchesNextDocument then
                    pendingEventRangeSettlement <- None
                    false
                else
                    settlePendingEventRangeProjectionFor next nextPreparedData
            // A superseded reply may still provide useful resident data. Its local
            // indices cannot replace the newer gesture's absolute time interval.
            latestMainPlotWindow |> Option.iter (fun window ->
                let total = next.Document |> Option.map (fun document -> RendererModel.referenceTimelineForDocumentPrepared document nextPreparedData |> Array.length) |> Option.defaultValue 0
                setUiState (applyResolvedViewportWindow total window uiState.Value))
            let eventRangeSettlementOwnsViewportScope =
                RendererModel.eventRangeSettlementOwnsViewportScope
                    viewportScopeChanged
                    (pendingEventRangeMatchesNextDocument || pendingNavigationMatches)
                    eventRangeSettlementConsumed
                    (pendingEventRangeSettlement.IsSome || pendingNavigationMatches)
            if eventRangeSettlementOwnsViewportScope && (eventRangeSettlementConsumed || pendingNavigationMatches) then
                next.Document
                |> Option.iter (fun document ->
                    defaultViewportAppliedToCanvas <- Some(viewportScopeKey next document))
            let topologyChanged =
                next.Identity <> committedState.Identity
                || not (sameDocumentPresentation committedState next)
                || nextChartTopology <> observedChartTopology
            retainedMainPlotCoverage <- if retainMainPlotFrame then Some next else None
            if not (isNull chartStackElement) then
                chartStackElement.SetAttribute("data-main-plot-retained-frame", if retainMainPlotFrame then "true" else "false")
            if retainMainPlotFrame then
                // The reply is valid transport progress, but it cannot render the
                // newer queued interval. Release dispatch without publishing an
                // unrelated resident; the currently displayed bars remain valid.
                ()
            elif topologyChanged then
                beginProjection next |> ignore
                chartRenderReason <-
                    if next.Identity <> committedState.Identity then "identity"
                    elif next.DocumentRevision <> committedState.DocumentRevision then "document-revision"
                    else "topology-signature"
                observedChartTopology <- nextChartTopology
                match next.Document with
                | Some document ->
                    let maximumVisibleBars = maximumVisibleBarsFor document
                    let nextTimeline = RendererModel.referenceTimelineForDocumentPrepared document nextPreparedData
                    let currentUi = uiState.Value
                    let generalOldTimeline = RendererModel.referenceTimelineForDocumentPrepared document latestPreparedData
                    let generalOldWindow =
                        RendererModel.resolveWindow
                            options.MinimumVisibleBars
                            maximumVisibleBars
                            generalOldTimeline.Length
                            currentUi.FollowLatest
                            currentUi.Window
                    let reanchored =
                        if viewportScopeChanged && not eventRangeSettlementOwnsViewportScope then
                            pendingBoundaryPan <- None
                            Some(
                                RendererModel.initialViewportWindowForCoverage
                                    options.MinimumVisibleBars
                                    options.DefaultVisibleBars
                                    maximumVisibleBars
                                    nextTimeline.Length
                                    document.DefaultView
                                    (coverageProjection next))
                        else
                            match pendingBoundaryPan with
                            | Some pending ->
                                match readLoadedCoverage document.DefaultView next.Data with
                                | Some projection
                                    when projection.QueryGeneration >= pending.QueryGeneration ->
                                    match pending.TargetStartObservationOrdinal with
                                    | Some targetStart ->
                                        match
                                            RendererModel.coverageIntentProjectionSettlement
                                                options.MinimumVisibleBars
                                                maximumVisibleBars
                                                nextTimeline.Length
                                                targetStart
                                                pending.ObservationCount
                                                pending.QueryGeneration
                                                uiState.Value.PendingActionId.IsSome
                                                projection
                                        with
                                        | TaCoverageIntentProjectionSettlement.Reanchor window ->
                                            residentNavigatorAuthority.Value <-
                                                RendererModel.tryCrossAxisResidentNavigatorAuthority
                                                    targetStart
                                                    pending.ObservationCount
                                                    projection
                                            pendingBoundaryPan <- None
                                            Some window
                                        | TaCoverageIntentProjectionSettlement.Reject ->
                                            pendingBoundaryPan <- None
                                            rejectNavigatorDraft "Accepted coverage frame does not contain the requested viewport."
                                            None
                                        | TaCoverageIntentProjectionSettlement.Await -> None
                                    | None ->
                                        match
                                            RendererModel.navigatorAdjacentProjectionSettlement
                                                options.MinimumVisibleBars
                                                maximumVisibleBars
                                                pending.LegacyDelta
                                                pending.IntentTimeline
                                                nextTimeline
                                                { pending.IntentWindow with Count = pending.ObservationCount }
                                                pending.QueryGeneration
                                                uiState.Value.PendingActionId.IsSome
                                                projection
                                        with
                                        | TaCoverageIntentProjectionSettlement.Reanchor window ->
                                            pendingBoundaryPan <- None
                                            Some window
                                        | TaCoverageIntentProjectionSettlement.Await -> None
                                        | TaCoverageIntentProjectionSettlement.Reject ->
                                            pendingBoundaryPan <- None
                                            rejectNavigatorDraft "Accepted adjacent coverage does not retain the requested time anchor."
                                            None
                                | _ when pending.TargetStartObservationOrdinal.IsNone
                                         && RendererModel.coverageExtended pending.Direction pending.IntentTimeline nextTimeline ->
                                    pendingBoundaryPan <- None
                                    RendererModel.tryReanchorWindow
                                        options.MinimumVisibleBars
                                        maximumVisibleBars
                                        pending.LegacyDelta
                                        pending.IntentTimeline
                                        nextTimeline
                                        pending.IntentWindow
                                | _ -> None
                            | _ when not eventRangeSettlementConsumed
                                     && pendingEventRangeSettlement.IsNone
                                     && not currentUi.FollowLatest
                                     && generalOldTimeline.Length > 0
                                     && nextTimeline.Length > generalOldTimeline.Length ->
                                RendererModel.tryReanchorWindow
                                    options.MinimumVisibleBars
                                    maximumVisibleBars
                                    0
                                    generalOldTimeline
                                    nextTimeline
                                    generalOldWindow
                            | _ -> None
                    match reanchored with
                    | Some window ->
                        setUiState (applyResolvedViewportWindow nextTimeline.Length window currentUi)
                        cursorIndex.Value <- None
                        if viewportScopeChanged then
                            defaultViewportAppliedToCanvas <- Some(viewportScopeKey next document)
                    | None -> ()
                | None -> pendingBoundaryPan <- None
                chartCommittedFrame.Value <- next, nextPreparedData
                shellPreparedFrame.Value <- next, nextPreparedData
            elif refreshRows then
                let projectionCandidateGeneration = beginProjection next
                shellPreparedFrame.Value <- next, nextPreparedData
                scheduleRowDataRefresh projectionCandidateGeneration next nextPreparedData
            if not retainMainPlotFrame then latestPreparedData <- nextPreparedData
            observedDataState <- next
            if retainMainPlotFrame then
                // No visual commit will occur for this superseded resident.
                // Wake the queued request after its valid transport preparation.
                scheduleNextFrame flushQueuedViewportIntent
            settlePendingQueryViewportFor next nextPreparedData
            |> publishPendingQueryViewportFeedback

        let acceptPreparedData refreshRows (next: RuntimeState) nextPreparedData =
            let staleCoverageCandidate =
                match pendingBoundaryPan, next.Document with
                | Some pending, Some document ->
                    RendererModel.isStaleCoverageCandidate pending.QueryGeneration document.DefaultView
                | _ -> false

            if not staleCoverageCandidate then
                acceptPreparedDataCore refreshRows next nextPreparedData
                true
            else
                false

        let rec scheduleFullPreparation () =
            preparationGeneration <- preparationGeneration + 1
            let generation = preparationGeneration
            preparationPending.Value <- true
            viewportDataReady.Value <- false
            let candidate = runtimeState.Value
            let data = candidate.Data
            if initialGlobalPhase.Value then
                shellPreparedFrame.Value <-
                    candidate,
                    { RawData = data
                      ResolvedAxes = Map.empty
                      ResolvedSeries = Map.empty }
            RendererModel.prepareDataScheduled
                (createPreparationSchedule generation (RendererModel.preparationWorkBudget true))
                data
                (fun prepared ->
                    if generation = preparationGeneration then
                        let current = runtimeState.Value
                        let staleCoverageCandidate =
                            match pendingBoundaryPan, current.Document with
                            | Some pending, Some document ->
                                RendererModel.isStaleCoverageCandidate pending.QueryGeneration document.DefaultView
                            | _ -> false
                        // A scheduled candidate belongs to the exact data snapshot it decoded.
                        // Never pair stale prepared rows with a newer runtime envelope.
                        if
                            not staleCoverageCandidate
                            && not (runtimeDataChanged candidate current)
                            && sameDocumentPresentation candidate current
                            && ProjectionCommitGate.sameProjectionState candidate current
                        then
                            latestPreparedData <- prepared
                            observedChartTopology <- chartTopologySignaturePrepared current prepared
                            observedDataState <- current
                            preparedDataReady <- true
                            applyDocumentDefaultViewport current prepared
                            beginProjection current |> ignore
                            chartCommittedFrame.Value <- current, prepared
                            shellPreparedFrame.Value <- current, prepared
                            settlePendingQueryViewportFor current prepared
                            |> publishPendingQueryViewportFeedback
                            viewportDataReady.Value <- true
                            preparationPending.Value <- false
                            scheduleNextFrame (fun () ->
                                if generation = preparationGeneration then
                                    initialGlobalPhase.Value <- false)
                        elif staleCoverageCandidate then
                            viewportDataReady.Value <- true
                            preparationPending.Value <- false
                        else
                            scheduleFullPreparation ())

        let scheduleIncrementalPreparation next =
            preparationGeneration <- preparationGeneration + 1
            let generation = preparationGeneration
            let previousState = observedDataState
            let previous = latestPreparedData
            let previousCoverageProjection =
                previousState.Document
                |> Option.bind (fun document ->
                    readLoadedCoverage document.DefaultView previous.RawData)
            let previousReferenceLength =
                previousState.Document
                |> Option.map (fun document -> RendererModel.referenceTimelineForDocumentPrepared document previous |> Array.length)
                |> Option.defaultValue 0
            observedDataState <- next
            let nextCoverageProjection = coverageProjection next
            let coverageChanged = previousCoverageProjection <> nextCoverageProjection
            if coverageChanged then
                preparationPending.Value <- true
                viewportDataReady.Value <- false
            let accept prepared =
                if generation = preparationGeneration then
                    let current = runtimeState.Value
                    let currentMatchesCandidate =
                        not (runtimeDataChanged next current)
                        && (not coverageChanged
                            || (sameDocumentPresentation next current
                                && ProjectionCommitGate.sameProjectionState next current))
                    if currentMatchesCandidate then
                        match previousCoverageProjection, current.Document, coverageProjection current with
                        | Some previousProjection, Some document, Some currentProjection when coverageChanged ->
                            let currentReferenceLength =
                                RendererModel.referenceTimelineForDocumentPrepared document prepared
                                |> Array.length
                            RendererModel.tryBootstrapCoverageExpansionWindow
                                options.MinimumVisibleBars
                                (maximumVisibleBarsFor document)
                                previousReferenceLength
                                currentReferenceLength
                                uiState.Value.FollowLatest
                                uiState.Value.Window
                                previousProjection
                                currentProjection
                            |> Option.iter (fun window ->
                                setUiState (applyResolvedViewportWindow currentReferenceLength window uiState.Value)
                                cursorIndex.Value <- None)
                        | _ -> ()
                        // Document/view metadata may advance without scheduling another data preparation.
                        // Pair the completed candidate with the latest compatible runtime envelope so
                        // metadata can advance without attaching stale decoded data.
                        let accepted = acceptPreparedData true current prepared
                        if coverageChanged then
                            if accepted && retainedMainPlotCoverage.IsNone then
                                chartCommittedFrame.Value <- current, prepared
                            viewportDataReady.Value <- true
                            preparationPending.Value <- false
                    elif coverageChanged then
                        viewportDataReady.Value <- true
                        preparationPending.Value <- false
            let reusedCoverageData =
                if coverageChanged && previousState.Identity = next.Identity then
                    match previousState.Document, next.Document with
                    | Some previousDocument, Some nextDocument ->
                        RendererModel.tryReuseCoverageOnlyPreparedData previousDocument.DefaultView nextDocument.DefaultView previous next.Data
                    | _ -> None
                else None
            match reusedCoverageData with
            | Some prepared ->
                // Metadata-only navigation still completes through the guarded scheduled accept path.
                let schedule = createPreparationSchedule generation (RendererModel.preparationWorkBudget false)
                schedule (fun () -> accept prepared)
            | None when coverageChanged ->
                // A changed active-detail page is a replacement, not an append-only patch.
                // Rebuild whenever any key or non-coverage raw reference changed.
                RendererModel.prepareDataScheduled (createPreparationSchedule generation (RendererModel.preparationWorkBudget false)) next.Data accept
            | None ->
                RendererModel.prepareDataIncrementalScheduled (createPreparationSchedule generation (RendererModel.preparationWorkBudget false)) previous next.Data accept

        let clearGlobalResidentIntent generation intent =
            if pendingGlobalResidentGeneration = generation && pendingGlobalResidentIntent = Some intent then
                pendingGlobalResidentIntent <- None
                globalResidentDraft.Value <- None
                if generation = viewportIntentGeneration then draftWindow.Value <- None

        let settleGlobalResidentProjection (next: RuntimeState) =
            match pendingGlobalResidentIntent, next.Document with
            | Some intent, Some document ->
                match readLoadedCoverage document.DefaultView next.Data with
                | Some projection when RendererModel.globalResidentProjectionMatches intent projection ->
                    clearGlobalResidentIntent pendingGlobalResidentGeneration intent
                | Some projection ->
                    let expectedRevision = intent.ExpectedCoverageRevision |> Option.defaultValue -1L
                    if uiState.Value.PendingActionId.IsNone
                       && projection.QueryGeneration >= intent.QueryGeneration && projection.CoverageRevision > expectedRevision then
                        clearGlobalResidentIntent pendingGlobalResidentGeneration intent
                | None -> ()
            | _ -> ()

        runtimeState.View
        |> View.Sink (fun next ->
            let dataChanged = runtimeDataChanged observedDataState next
            if publishedGlobalKey.IsSome then
                retainOrResetGlobalContent next
            if globalImageReadOnly.Value then
                cancelGlobalResidentDrag |> Option.iter (fun cancel -> cancel ())
            if guideScope next <> guideScope observedDataState then
                guides.Value <- []
                guideTool.Value <- None
            let viewportScopeChanged =
                next.Document
                |> Option.map (fun document -> defaultViewportAppliedToCanvas <> Some(viewportScopeKey next document))
                |> Option.defaultValue false
            let pendingEventRangeMatchesNextDocument =
                next.Document |> Option.exists pendingEventRangeMatchesDocument
            let pendingNavigationMatches =
                next.Document |> Option.exists (pendingNavigationMatchesNextDocument next)
            let eventRangeSettlementOwnsPreparation =
                RendererModel.eventRangeSettlementOwnsViewportScope
                    viewportScopeChanged
                    (pendingEventRangeMatchesNextDocument || pendingNavigationMatches)
                    false
                    (pendingEventRangeSettlement.IsSome || pendingNavigationMatches)
            if next.Identity <> observedDataState.Identity then
                cancelMainPlotDrag |> Option.iter (fun cancel -> cancel ())
                cancelGlobalResidentDrag |> Option.iter (fun cancel -> cancel ())
                preparedDataReady <- false
                initialGlobalPhase.Value <- true
                pendingGlobalResidentIntent <- None
                globalResidentDraft.Value <- None
                pendingBoundaryPan <- None
                pendingEventRangeSettlement <- None
                retainedMainPlotCoverage <- None
                pendingQueryViewportSettlement <- None
                setQueryViewportSettlementDiagnostics
                    { queryViewportSettlementDiagnostics with
                        Pending = false
                        Outcome = "identity-reset"
                        CurrentDataRevision = Some next.DataRevision
                        CurrentQueryGeneration = None
                        Selection = None
                        Applied = None }
                residentNavigatorAuthority.Value <- None
                queuedViewportIntent <- None
                draftWindow.Value <- None
                clearNavigatorPreview ()
                setUiState (resetUiStateForIdentity uiState.Value)
                cursorIndex.Value <- None
                observedDataState <- next
                scheduleFullPreparation ()
            elif not preparedDataReady then
                if dataChanged then
                    observedDataState <- next
                    scheduleFullPreparation ()
                else
                    observedDataState <- next
            else
                if dataChanged then
                    if viewportScopeChanged then
                        if not eventRangeSettlementOwnsPreparation then
                            queuedViewportIntent <- None
                            pendingBoundaryPan <- None
                            residentNavigatorAuthority.Value <- None
                            pendingEventRangeSettlement <- None
                            if finishNavigatorDrag.IsNone then
                                draftWindow.Value <- None
                        observedDataState <- next
                        scheduleFullPreparation ()
                    else
                        scheduleIncrementalPreparation next
                else
                    match retainedMainPlotCoverage with
                    | Some retained when ProjectionCommitGate.sameProjectionState retained next ->
                        // Metadata does not provide a replacement for retained
                        // visible bars. Do not pair its envelope with old data.
                        retainedMainPlotCoverage <- Some next
                        observedDataState <- next
                    | _ -> acceptPreparedData false next latestPreparedData |> ignore
            flushQueuedViewportIntent ())
        scheduleFullPreparation ()
        let chartCommittedFrameView: View<RuntimeState * TaPreparedRendererData> = chartCommittedFrame.View

        let actionAllowed actionName =
            runtimeState.Value.Document
            |> Option.map _.AllowedActions
            |> Option.defaultValue [||]
            |> Array.contains actionName

        let referenceLength () =
            match runtimeState.Value.Document with
            | None -> 0
            | Some document -> RendererModel.referenceTimelineForDocumentPrepared document latestPreparedData |> Array.length

        let maximumVisibleBarsNow () =
            runtimeState.Value.Document
            |> Option.map maximumVisibleBarsFor
            |> Option.defaultValue options.MaximumVisibleBars

        let resolvedWindow ui =
            RendererModel.resolveWindow
                options.MinimumVisibleBars
                (maximumVisibleBarsNow ())
                (referenceLength ())
                ui.FollowLatest
                ui.Window

        let navigatorRatios window =
            match runtimeState.Value.Document with
            | None -> RendererModel.selectionRatios (referenceLength ()) window
            | Some document ->
                let timeline = RendererModel.referenceTimelineForDocumentPrepared document latestPreparedData
                match readLoadedCoverage document.DefaultView runtimeState.Value.Data with
                | Some projection ->
                    RendererModel.overviewSelectionRatios projection timeline window
                    |> Option.defaultWith (fun () ->
                        RendererModel.coverageNavigatorWindow timeline.Length window projection
                        |> Option.map (fun (_, total, globalWindow) -> RendererModel.selectionRatios total globalWindow)
                        |> Option.defaultValue (RendererModel.selectionRatios timeline.Length window))
                | None -> RendererModel.selectionRatios timeline.Length window

        let commitLocalWindow followLatest window =
            let current = uiState.Value
            let total = referenceLength ()
            let bounded = RendererModel.resolveWindow options.MinimumVisibleBars (maximumVisibleBarsNow ()) total followLatest window
            let changed = bounded <> resolvedWindow current || followLatest <> current.FollowLatest
            setViewportUiState
                { current with
                    Window = bounded
                    FollowLatest = followLatest
                    CursorIndex = None }
            cursorIndex.Value <- None
            changed, bounded

        settlePendingCoverageProjection <- fun () ->
            let preparedState, preparedData = shellPreparedFrame.Value
            match pendingBoundaryPan, preparedState.Document with
            | Some pending, Some document ->
                match
                    pending.TargetStartObservationOrdinal,
                    readLoadedCoverage document.DefaultView preparedState.Data
                with
                | Some targetStart, Some projection ->
                    let timeline = RendererModel.referenceTimelineForDocumentPrepared document preparedData
                    match
                        RendererModel.coverageIntentProjectionSettlement
                            options.MinimumVisibleBars
                            (maximumVisibleBarsFor document)
                            timeline.Length
                            targetStart
                            pending.ObservationCount
                            pending.QueryGeneration
                            false
                            projection
                    with
                    | TaCoverageIntentProjectionSettlement.Reanchor window ->
                        residentNavigatorAuthority.Value <-
                            RendererModel.tryCrossAxisResidentNavigatorAuthority
                                targetStart
                                pending.ObservationCount
                                projection
                        pendingBoundaryPan <- None
                        let followLatest = window.StartIndex = RendererModel.viewportMaximumStart timeline.Length window
                        commitLocalWindow followLatest window |> ignore
                        true
                    | TaCoverageIntentProjectionSettlement.Reject ->
                        pendingBoundaryPan <- None
                        rejectNavigatorDraft "Accepted coverage frame does not contain the requested viewport."
                        true
                    | TaCoverageIntentProjectionSettlement.Await -> false
                | None, Some projection ->
                    let timeline = RendererModel.referenceTimelineForDocumentPrepared document preparedData
                    match
                        RendererModel.navigatorAdjacentProjectionSettlement
                            options.MinimumVisibleBars
                            (maximumVisibleBarsFor document)
                            pending.LegacyDelta
                            pending.IntentTimeline
                            timeline
                            { pending.IntentWindow with Count = pending.ObservationCount }
                            pending.QueryGeneration
                            false
                            projection
                    with
                    | TaCoverageIntentProjectionSettlement.Reanchor window ->
                        pendingBoundaryPan <- None
                        let followLatest = window.StartIndex = RendererModel.viewportMaximumStart timeline.Length window
                        commitLocalWindow followLatest window |> ignore
                        true
                    | TaCoverageIntentProjectionSettlement.Reject ->
                        pendingBoundaryPan <- None
                        rejectNavigatorDraft "Accepted adjacent coverage does not retain the requested time anchor."
                        true
                    | TaCoverageIntentProjectionSettlement.Await -> false
                | _ -> false
            | _ -> false

        let setWindowFromPreparedRange
            (expectedDocument: TaWorkspaceDocument)
            prepared
            (coverageIntent: TaCoverageWindowIntent option)
            followLatest
            window
            (rangeFor: TaWorkspaceDocument -> TaPreparedRendererData -> TaVisibleWindow -> TaVisibleEventRange option) =
            if not (localViewportDisabled runtimeState.Value.Poll) then
                match runtimeState.Value.Document with
                | Some document
                    when document.WorkspaceId = expectedDocument.WorkspaceId
                         && document.RowsRef = expectedDocument.RowsRef
                         && document.BaseRowId = expectedDocument.BaseRowId ->
                    let capturedTimeline = RendererModel.referenceTimelineForDocumentPrepared expectedDocument prepared
                    let bounded = RendererModel.resolveWindow options.MinimumVisibleBars (maximumVisibleBarsFor expectedDocument) capturedTimeline.Length followLatest window
                    let capturedMainPlot =
                        coverageIntent |> Option.forall (fun intent -> intent.Purpose = TaCoverageWindowPurpose.MainPlotPan)
                    let localWindow =
                        if capturedMainPlot && not (obj.ReferenceEquals(prepared, latestPreparedData)) then
                            RendererModel.tryRebaseMainPlotWindow capturedTimeline
                                (RendererModel.referenceTimelineForDocumentPrepared document latestPreparedData) bounded
                        else Some bounded
                    let changed =
                        match localWindow with
                        | Some local ->
                            let localFollowLatest =
                                if capturedMainPlot then local.StartIndex = RendererModel.viewportMaximumStart (referenceLength ()) local
                                else followLatest
                            commitLocalWindow localFollowLatest local |> fst
                        | None -> true
                    if changed then
                        beginLocalViewportIntent ()
                    if changed && actionAllowed "visible-range-changed" then
                        match rangeFor expectedDocument prepared bounded with
                        | Some range ->
                            sendOrQueueVisibleRangeAction
                                (SduiAction.VisibleRangeChanged(
                                    currentCanvasId (),
                                    { BaseRowId = range.BaseRowId
                                      StartEventTimeUtc = range.StartEventTimeUtc
                                      EndEventTimeExclusiveUtc = range.EndEventTimeExclusiveUtc
                                      MaximumBasePoints = min DynamicRuntimeDefaults.MaximumVisibleRangeBasePoints (max 1 (maximumVisibleBarsFor document))
                                      CoverageIntent = coverageIntent }))
                        | None -> draftWindow.Value <- None
                    else
                        draftWindow.Value <- None
                | _ -> draftWindow.Value <- None

        let setWindowFromPrepared (expectedDocument: TaWorkspaceDocument) prepared coverageIntent followLatest window =
            setWindowFromPreparedRange
                expectedDocument
                prepared
                coverageIntent
                followLatest
                window
                RendererModel.visibleEventRangePrepared

        let setNavigatorWindowFromPrepared
            (expectedDocument: TaWorkspaceDocument)
            prepared
            projection
            drag
            activeCount
            followLatest
            window =
            let coverageIntent =
                RendererModel.tryNavigatorGestureEventRangeIntent drag activeCount (maximumVisibleBarsFor expectedDocument) projection window
            setWindowFromPreparedRange
                expectedDocument
                prepared
                coverageIntent
                followLatest
                window
                (fun document currentPrepared currentWindow ->
                    RendererModel.navigatorVisibleEventRangePrepared
                        document
                        currentPrepared
                        projection
                        currentWindow)

        let setOverviewWindowFromPrepared document prepared projection drag activeCount window =
            let maximumCount = maximumVisibleBarsFor document
            match RendererModel.overviewVisibleEventRangePrepared document prepared projection window,
                  RendererModel.tryNavigatorGestureEventRangeIntent drag activeCount maximumCount projection window with
            | Some range, Some intent ->
                let localPreview =
                    if uiState.Value.PendingActionId.IsNone
                       && pendingBoundaryPan.IsNone
                       && queuedViewportIntent.IsNone
                       && committedCoverageReady ()
                       && not (remoteDisabled runtimeState.Value.Poll)
                       && obj.ReferenceEquals(prepared, latestPreparedData) then
                        RendererModel.tryOverviewLocalMovePreview maximumCount document prepared projection drag activeCount window
                    else None
                localPreview |> Option.iter (fun local ->
                    let followLatest = local.StartIndex = RendererModel.viewportMaximumStart (referenceLength ()) local
                    commitLocalWindow followLatest local |> ignore)
                beginLocalViewportIntent ()
                sendOrQueueVisibleRangeAction
                    (SduiAction.VisibleRangeChanged(currentCanvasId (),
                        { BaseRowId=range.BaseRowId; StartEventTimeUtc=range.StartEventTimeUtc
                          EndEventTimeExclusiveUtc=range.EndEventTimeExclusiveUtc
                          MaximumBasePoints=maximumCount; CoverageIntent=Some intent }))
                localPreview.IsSome
            | _ ->
                rejectNavigatorDraft "Overview interval metadata is unavailable."
                false

        let setWindow followLatest window =
            match runtimeState.Value.Document with
            | Some document -> setWindowFromPrepared document latestPreparedData None followLatest window
            | None -> draftWindow.Value <- None

        let mutable rowVisibilitySequence = 0
        let mutable lastHostVisibilityAnchor: (CanvasInstanceId * string * int) option = None
        let setRowVisibility rowId visible =
            match onRowVisibility with
            | None ->
                let hidden =
                    if visible then Set.remove rowId uiState.Value.HiddenRows
                    else Set.add rowId uiState.Value.HiddenRows
                setUiState { uiState.Value with HiddenRows = hidden }
            | Some change when not (commandsDisabledNow ()) ->
                match runtimeState.Value.Document with
                | None -> ()
                | Some document ->
                    let window = resolvedWindow uiState.Value
                    let anchor =
                        RendererModel.visibleEventRangePrepared document latestPreparedData window
                        |> Option.map (fun range -> range.EndEventTimeExclusiveUtc, window.Count)
                        |> Option.orElseWith (fun () ->
                            lastHostVisibilityAnchor |> Option.bind (fun (canvas, rightEdge, count) ->
                                if canvas = currentCanvasId () then Some(rightEdge, count) else None))
                    match anchor with
                    | None -> setUiState { uiState.Value with Feedback = "The committed chart range is still loading." }
                    | Some(rightEdge, count) ->
                        lastHostVisibilityAnchor <- Some(currentCanvasId (), rightEdge, count)
                        beginLocalViewportIntent ()
                        rowVisibilitySequence <- rowVisibilitySequence + 1
                        let requestId = "row-visibility-" + rowId + "-" + string rowVisibilitySequence
                        setUiState { uiState.Value with PendingActionId = Some requestId; Feedback = "Updating visible scales…" }
                        change rowId visible rightEdge count (fun result ->
                            if uiState.Value.PendingActionId = Some requestId then
                                match result with
                                | Ok () -> setUiState { uiState.Value with PendingActionId = None; HiddenRows = Set.empty; Feedback = "" }
                                | Error issue -> setUiState { uiState.Value with PendingActionId = None; Feedback = issue })
            | Some _ -> ()

        let dispatchAdjacentCoverageNow direction delta =
            if actionAllowed "visible-range-changed" && preparedRowsReady.Value && not (localViewportDisabled runtimeState.Value.Poll) then
                match runtimeState.Value.Document with
                | Some document ->
                    match
                        RendererModel.tryAdjacentCoverageRange
                            direction
                            (min DynamicRuntimeDefaults.MaximumVisibleRangeBasePoints (max 1 (maximumVisibleBarsFor document)))
                            document
                            latestPreparedData
                    with
                    | Some change ->
                        let timeline = RendererModel.referenceTimelineForDocumentPrepared document latestPreparedData
                        let maximumVisibleBars = maximumVisibleBarsFor document
                        let window =
                            RendererModel.resolveWindow
                                options.MinimumVisibleBars
                                maximumVisibleBars
                                timeline.Length
                                uiState.Value.FollowLatest
                                uiState.Value.Window
                        let projection = readLoadedCoverage document.DefaultView runtimeState.Value.Data
                        let count = max 1 (min maximumVisibleBars window.Count)
                        let coverageIntent =
                            (match change.CoverageIntent with
                             | Some seed when seed.RangeAuthority = TaCoverageRangeAuthority.ProviderOpenEarlier ->
                                 match projection with
                                 | Some coverage ->
                                     TaLoadedCoverageCodec.tryProviderOpenEarlierWindowIntent
                                         (Some coverage.CoverageRevision)
                                         (coverage.QueryGeneration + 1L)
                                         count
                                 | None ->
                                     TaLoadedCoverageCodec.tryProviderOpenEarlierWindowIntent None 0L count
                             | _ ->
                                 projection
                                 |> Option.bind (fun coverage ->
                                     RendererModel.tryMainPlotPanCoverageIntent maximumVisibleBars timeline.Length window delta coverage))
                            |> Option.map (fun intent ->
                                { intent with
                                    Purpose = TaCoverageWindowPurpose.MainPlotPan })
                        let targetStart = coverageIntent |> Option.bind _.StartObservationOrdinal
                        let queryGeneration = coverageIntent |> Option.map _.QueryGeneration |> Option.defaultValue 0L
                        let request =
                            { change with
                                MaximumBasePoints = count
                                CoverageIntent = coverageIntent }
                        let pending =
                            { Direction = direction
                              LegacyDelta = delta
                              IntentTimeline = timeline
                              IntentWindow = window
                              TargetStartObservationOrdinal = targetStart
                              ObservationCount = count
                              QueryGeneration = queryGeneration }
                        sendOrQueuePreparedCoverageAction
                            (SduiAction.VisibleRangeChanged(currentCanvasId (), request))
                            pending
                            (if direction = PulseTrade.Comm.Spa.Dynamic.Renderer.TaCoverageDirection.Earlier then "Earlier coverage requested." else "Later coverage requested.")
                    | None ->
                        setUiState
                            { uiState.Value with
                                Feedback =
                                    if direction = PulseTrade.Comm.Spa.Dynamic.Renderer.TaCoverageDirection.Earlier then
                                        "Earlier coverage is outside the configured query boundary."
                                    else
                                        "Later coverage is outside the configured query boundary." }
                | None -> ()

        dispatchAdjacentCoverage <- dispatchAdjacentCoverageNow

        let dispatchNavigatorAdjacentCoverageNow direction delta observationCount successText =
            if actionAllowed "visible-range-changed" && preparedRowsReady.Value && not (localViewportDisabled runtimeState.Value.Poll) then
                match runtimeState.Value.Document with
                | Some document ->
                    let maximumVisibleBars = maximumVisibleBarsFor document
                    let requestObservationCount, viewportObservationCount =
                        RendererModel.navigatorAdjacentObservationCounts maximumVisibleBars observationCount
                    match
                        RendererModel.tryAdjacentCoverageRange
                            direction
                            requestObservationCount
                            document
                            latestPreparedData,
                        readLoadedCoverage document.DefaultView runtimeState.Value.Data
                    with
                    | Some range, Some projection ->
                        match
                            RendererModel.tryNavigatorAdjacentEventRangeIntent
                                direction
                                viewportObservationCount
                                projection
                        with
                        | Some intent ->
                            let effectiveIntent =
                                match range.CoverageIntent with
                                | Some providerOpen when providerOpen.RangeAuthority = TaCoverageRangeAuthority.ProviderOpenEarlier ->
                                    { providerOpen with
                                        ExpectedCoverageRevision = intent.ExpectedCoverageRevision
                                        QueryGeneration = intent.QueryGeneration
                                        ObservationCount = intent.ObservationCount
                                        Purpose = TaCoverageWindowPurpose.NavigatorWindow }
                                | _ -> intent
                            let timeline = RendererModel.referenceTimelineForDocumentPrepared document latestPreparedData
                            let currentWindow = resolvedWindow uiState.Value
                            let pending =
                                { Direction = direction
                                  LegacyDelta = delta
                                  IntentTimeline = timeline
                                  IntentWindow = currentWindow
                                  TargetStartObservationOrdinal = None
                                  ObservationCount = viewportObservationCount
                                  QueryGeneration = effectiveIntent.QueryGeneration }
                            let action =
                                SduiAction.VisibleRangeChanged(
                                    currentCanvasId (),
                                    { range with
                                        MaximumBasePoints = requestObservationCount
                                        CoverageIntent = Some effectiveIntent })
                            sendOrQueuePreparedCoverageAction action pending successText
                        | None -> rejectNavigatorDraft "Adjacent navigator coverage intent is invalid."
                    | _ ->
                        rejectNavigatorDraft
                            (if direction = PulseTrade.Comm.Spa.Dynamic.Renderer.TaCoverageDirection.Earlier then
                                "Earlier coverage is outside the configured query boundary."
                             else
                                "Later coverage is outside the configured query boundary.")
                | None -> rejectNavigatorDraft "Loaded coverage document is unavailable."

        dispatchNavigatorAdjacentCoverage <- dispatchNavigatorAdjacentCoverageNow

        let requestAdjacentCoverage direction delta =
            if actionAllowed "visible-range-changed" && preparedRowsReady.Value && not (localViewportDisabled runtimeState.Value.Poll) then
                beginLocalViewportIntent ()
                dispatchAdjacentCoverage direction delta

        let panWindow delta =
            let current = uiState.Value
            let total = referenceLength ()
            let visible = resolvedWindow current
            let requestedStart = visible.StartIndex + delta
            let maximumStart = RendererModel.viewportMaximumStart total visible
            if requestedStart < 0 then
                if remoteDisabled runtimeState.Value.Poll then
                    setWindow false { visible with StartIndex = 0 }
                else
                    requestAdjacentCoverage PulseTrade.Comm.Spa.Dynamic.Renderer.TaCoverageDirection.Earlier delta
            elif requestedStart > maximumStart then
                if remoteDisabled runtimeState.Value.Poll then
                    setWindow true { visible with StartIndex = maximumStart }
                else
                    requestAdjacentCoverage PulseTrade.Comm.Spa.Dynamic.Renderer.TaCoverageDirection.Later delta
            else
                let candidate =
                    RendererModel.clampWindow
                        options.MinimumVisibleBars
                        (maximumVisibleBarsNow ())
                        total
                        { visible with StartIndex = requestedStart }
                let followLatest = candidate.StartIndex = RendererModel.viewportMaximumStart total candidate
                setWindow followLatest candidate

        let commitMainPlotPan delta document prepared committed projection =
            let timeline = RendererModel.referenceTimelineForDocumentPrepared document prepared
            match RendererModel.tryMainPlotPanWindow timeline.Length committed delta with
            | Some next ->
                let followLatest = next.StartIndex = RendererModel.viewportMaximumStart timeline.Length next
                match RendererModel.tryMainPlotEventRangeIntent projection next with
                | Some intent -> setWindowFromPrepared document prepared (Some intent) followLatest next
                | None -> draftWindow.Value <- None
            | _ ->
                match RendererModel.mainPlotPanBoundaryDirection timeline.Length committed delta with
                | Some direction -> requestAdjacentCoverage direction delta
                | None ->
                    draftWindow.Value <- None
                    setUiState { uiState.Value with Feedback = "Main-plot pan is outside the captured formal-base range." }

        let consumeMainPlotClickSuppression () =
            let suppress = suppressNextMainPlotClick
            suppressNextMainPlotClick <- false
            suppress

        let toggleMainPlotMode (_: Element) (_: Event) =
            cancelMainPlotDrag |> Option.iter (fun cancel -> cancel ())
            mainPlotInteractionMode.Value <-
                RendererModel.toggleMainPlotInteractionMode mainPlotInteractionMode.Value
            cursorIndex.Value <- None

        let startMainPlotDrag (plotRoot: Element) (rawEvent: Event) =
            let event = rawEvent :?> MouseEvent
            if
                event.Button = 0
                && finishMainPlotDrag.IsNone
                && finishNavigatorDrag.IsNone
                && finishGlobalResidentDrag.IsNone
                && not (viewportCommandsDisabledNow ())
            then
                let bounds = plotRoot.GetBoundingClientRect()
                let committed = resolvedWindow uiState.Value
                if bounds.Width > 0.0 && committed.Count > 0 then
                    event.PreventDefault()
                    event.StopPropagation()
                    let startClientX = float event.ClientX
                    let pointerDocument = runtimeState.Value.Document
                    let pointerPreparedData = latestPreparedData
                    let pointerReferenceLength = referenceLength ()
                    let pointerProjection =
                        pointerDocument
                        |> Option.bind (fun document ->
                            readLoadedCoverage document.DefaultView runtimeState.Value.Data)
                    let drag =
                        RendererModel.mainPlotInteractionDrag
                            mainPlotInteractionMode.Value
                            bounds.Width
                            (startClientX - bounds.Left)
                    let mutable latestClientX = startClientX
                    let mutable latestDelta = 0
                    let mutable latestRangeWindow: TaVisibleWindow option = None
                    let mutable moved = false
                    let mutable pendingDraft: TaVisibleWindow option = None
                    let mutable draftFrameScheduled = false
                    let rangePreview = plotRoot.QuerySelector("[data-testid='ta-main-plot-range-preview']")
                    let pointerTimeline =
                        pointerDocument
                        |> Option.map (fun document -> RendererModel.referenceTimelineForDocumentPrepared document pointerPreparedData)
                        |> Option.defaultValue [||]
                    let publishBoundaryTimes preview =
                        let rowId = plotRoot.GetAttribute("data-ptcs-ta-point-row-id")
                        mainPlotBoundaryPreview.Value <- preview |> Option.map (fun (first,last) -> rowId,first,last)

                    let hideRangePreview () =
                        publishBoundaryTimes None
                        if not (isNull rangePreview) then
                            rangePreview.SetAttribute("data-preview-visible", "false")
                            rangePreview.SetAttribute("data-preview-width", "0")
                            rangePreview.SetAttribute("width", "0")
                            rangePreview.SetAttribute("visibility", "hidden")

                    let updateRangePreview currentClientX =
                        match mainPlotInteractionMode.Value with
                        | TaMainPlotInteractionMode.Cursor -> hideRangePreview ()
                        | TaMainPlotInteractionMode.Resize when not (isNull rangePreview) ->
                            let startX, previewWidth =
                                RendererModel.mainPlotRangePreviewBounds
                                    bounds.Width
                                    (startClientX - bounds.Left)
                                    (currentClientX - bounds.Left)
                            let endX = startX + previewWidth
                            let visible = moved && previewWidth > 0.0
                            let svgScale = 1000.0 / bounds.Width
                            rangePreview.SetAttribute("data-preview-visible", if visible then "true" else "false")
                            rangePreview.SetAttribute("data-preview-start-x", fixedText startX)
                            rangePreview.SetAttribute("data-preview-end-x", fixedText endX)
                            rangePreview.SetAttribute("data-preview-width", fixedText previewWidth)
                            rangePreview.SetAttribute("x", fixedText (startX * svgScale))
                            rangePreview.SetAttribute("width", fixedText (previewWidth * svgScale))
                            rangePreview.SetAttribute("visibility", if visible then "visible" else "hidden")
                        | TaMainPlotInteractionMode.Resize -> ()

                    hideRangePreview ()

                    let flushDraft () =
                        draftFrameScheduled <- false
                        match pendingDraft with
                        | Some draft ->
                            pendingDraft <- None
                            draftWindow.Value <- Some draft
                        | None -> ()

                    let scheduleDraft draft =
                        pendingDraft <- Some draft
                        if not draftFrameScheduled then
                            draftFrameScheduled <- true
                            JS.RequestAnimationFrame(fun _ -> flushDraft ()) |> ignore

                    let update (pointerEvent: Event) =
                        let mouse = pointerEvent :?> MouseEvent
                        latestClientX <- float mouse.ClientX
                        latestDelta <-
                            match drag with
                            | TaWindowDrag.Move ->
                                RendererModel.mainPlotAnchoredPanDelta
                                    committed.Count
                                    bounds.Left
                                    bounds.Width
                                    startClientX
                                    latestClientX
                            | _ ->
                                -(RendererModel.mainPlotPanDelta
                                    committed.Count
                                    bounds.Width
                                    startClientX
                                    latestClientX)
                        moved <-
                            moved
                            || RendererModel.mainPlotDragExceededThreshold
                                RendererModel.MainPlotDragThresholdCssPixels
                                startClientX
                                latestClientX
                        updateRangePreview latestClientX
                        if moved then
                            let total = referenceLength ()
                            let draft =
                                match drag with
                                | TaWindowDrag.SelectRange ->
                                    RendererModel.tryMainPlotRangeWindow
                                        options.MinimumVisibleBars
                                        (maximumVisibleBarsNow ())
                                        pointerReferenceLength
                                        committed
                                        bounds.Width
                                        (startClientX - bounds.Left)
                                        (latestClientX - bounds.Left)
                                | _ ->
                                    Some(RendererModel.previewWindowBounds
                                        options.MinimumVisibleBars
                                        (maximumVisibleBarsNow ())
                                        total committed drag latestDelta)
                            latestRangeWindow <- draft
                            draft |> Option.bind (RendererModel.visibleBoundaryTimes pointerTimeline) |> publishBoundaryTimes
                            draft |> Option.iter scheduleDraft
                            plotRoot.SetAttribute("data-main-plot-drag-outcome", "moving")
                            plotRoot.SetAttribute("data-main-plot-drag-delta", string latestDelta)

                    let mutable moveHandler: Action<Event> = null
                    let mutable upHandler: Action<Event> = null
                    let mutable cancelHandler: Action<Event> = null

                    let cleanup () =
                        if not (isNull moveHandler) then JS.Document.RemoveEventListener("pointermove", moveHandler)
                        if not (isNull upHandler) then JS.Document.RemoveEventListener("pointerup", upHandler)
                        if not (isNull cancelHandler) then JS.Document.RemoveEventListener("pointercancel", cancelHandler)
                        finishMainPlotDrag <- None
                        cancelMainPlotDrag <- None
                        pendingDraft <- None
                        hideRangePreview ()
                        let cursor =
                            match mainPlotInteractionMode.Value with
                            | TaMainPlotInteractionMode.Cursor -> "crosshair"
                            | TaMainPlotInteractionMode.Resize -> "ew-resize"
                        (plotRoot |> As<HTMLElement>).Style.SetProperty("cursor", cursor)

                    let finish pointerEvent =
                        update pointerEvent
                        cleanup ()
                        if moved then
                            suppressNextMainPlotClick <- true
                            JS.SetTimeout (fun () -> suppressNextMainPlotClick <- false) 250 |> ignore
                            plotRoot.SetAttribute("data-main-plot-drag-outcome", "committed")
                            match drag with
                            | TaWindowDrag.Move ->
                                match pointerDocument, pointerProjection with
                                | Some document, Some projection -> commitMainPlotPan latestDelta document pointerPreparedData committed projection
                                | _ -> draftWindow.Value <- None
                            | TaWindowDrag.SelectRange ->
                                match latestRangeWindow, pointerDocument with
                                | Some draft, Some document ->
                                    let followLatest, next =
                                        RendererModel.commitWindowBounds
                                            options.MinimumVisibleBars
                                            (maximumVisibleBarsNow ())
                                            pointerReferenceLength
                                            draft
                                    setWindowFromPrepared document pointerPreparedData None followLatest next
                                | _ -> draftWindow.Value <- None
                            | _ -> draftWindow.Value <- None
                        else
                            draftWindow.Value <- None
                            plotRoot.SetAttribute("data-main-plot-drag-outcome", "click")

                    let cancel () =
                        cleanup ()
                        draftWindow.Value <- None
                        plotRoot.SetAttribute("data-main-plot-drag-outcome", "cancelled")

                    moveHandler <-
                        Action<Event>(fun pointerEvent ->
                            update pointerEvent
                            if moved then pointerEvent.PreventDefault())
                    upHandler <- Action<Event>(finish)
                    cancelHandler <- Action<Event>(fun _ -> cancel ())
                    finishMainPlotDrag <- Some finish
                    cancelMainPlotDrag <- Some cancel
                    plotRoot.SetAttribute("data-main-plot-drag-outcome", "tracking")
                    plotRoot.SetAttribute("data-main-plot-drag-capture", "document")
                    (plotRoot |> As<HTMLElement>).Style.SetProperty(
                        "cursor",
                        match drag with
                        | TaWindowDrag.Move -> "grabbing"
                        | _ -> "ew-resize")
                    JS.Document.AddEventListener("pointermove", moveHandler)
                    JS.Document.AddEventListener("pointerup", upHandler)
                    JS.Document.AddEventListener("pointercancel", cancelHandler)

        let zoomWindow delta =
            let current = uiState.Value
            let visible = resolvedWindow current
            setWindow current.FollowLatest { visible with Count = visible.Count + delta }

        let resetWindow () =
            setWindow true { StartIndex = 0; Count = options.DefaultVisibleBars }
            setUiState { uiState.Value with Feedback = "Local view reset." }

        let setWindowCount count =
            let total = referenceLength ()
            let boundedCount = max options.MinimumVisibleBars (min total count)
            setWindow true { StartIndex = max 0 (total - boundedCount); Count = boundedCount }

        let applyLoadedCoverageIntent
            (document: TaWorkspaceDocument)
            (preparedData: TaPreparedRendererData)
            (timeline: string array)
            (currentWindow: TaVisibleWindow)
            (projection: TaLoadedCoverageProjection)
            (intent: TaCoverageWindowIntent)
            successText =
            let targetStart = intent.StartObservationOrdinal |> Option.defaultValue 0L
            let activeStart = projection.ActiveDetail.StartObservationOrdinal
            let activeCount = max 0 (min timeline.Length projection.ActiveDetail.ObservationCount)
            let activeEnd = activeStart + int64 activeCount
            let targetEnd = targetStart + int64 intent.ObservationCount
            if targetStart >= activeStart && targetEnd <= activeEnd then
                setWindow
                    (targetEnd = RendererModel.navigationDomainCount projection)
                    { StartIndex = int (targetStart - activeStart)
                      Count = intent.ObservationCount }
            else
                let currentGlobalStart = activeStart + int64 currentWindow.StartIndex
                let direction =
                    if targetStart < currentGlobalStart then
                        PulseTrade.Comm.Spa.Dynamic.Renderer.TaCoverageDirection.Earlier
                    else
                        PulseTrade.Comm.Spa.Dynamic.Renderer.TaCoverageDirection.Later
                match RendererModel.tryAdjacentCoverageRange direction intent.ObservationCount document preparedData with
                | Some range ->
                    let pending =
                        { Direction = direction
                          LegacyDelta = if direction = PulseTrade.Comm.Spa.Dynamic.Renderer.TaCoverageDirection.Earlier then -currentWindow.Count else currentWindow.Count
                          IntentTimeline = timeline
                          IntentWindow = currentWindow
                          TargetStartObservationOrdinal = intent.StartObservationOrdinal
                          ObservationCount = intent.ObservationCount
                          QueryGeneration = intent.QueryGeneration }
                    let action =
                        SduiAction.VisibleRangeChanged(
                            currentCanvasId (),
                            { range with
                                MaximumBasePoints = intent.ObservationCount
                                CoverageIntent = Some intent })
                    startCoverageWindowAction action pending successText
                | None ->
                    rejectNavigatorDraft "Loaded coverage is outside the configured query boundary."

        dispatchCoverageWindow <- fun targetStart targetCount successText ->
            match runtimeState.Value.Document with
            | Some document ->
                let timeline = RendererModel.referenceTimelineForDocumentPrepared document latestPreparedData
                let currentWindow = resolvedWindow uiState.Value
                match readLoadedCoverage document.DefaultView runtimeState.Value.Data with
                | Some projection ->
                    match RendererModel.tryLoadedCoverageWindowIntentAt projection targetStart targetCount with
                    | Some intent ->
                        applyLoadedCoverageIntent document latestPreparedData timeline currentWindow projection intent successText
                    | None ->
                        rejectNavigatorDraft "Loaded coverage target is no longer available."
                | None ->
                    rejectNavigatorDraft "Loaded coverage is unavailable."
            | None -> rejectNavigatorDraft "Loaded coverage document is unavailable."

        let withLoadedCoverage operation =
            match runtimeState.Value.Document with
            | Some document ->
                let timeline = RendererModel.referenceTimelineForDocumentPrepared document latestPreparedData
                let currentWindow = resolvedWindow uiState.Value
                match readLoadedCoverage document.DefaultView runtimeState.Value.Data with
                | Some projection -> operation document timeline currentWindow projection
                | None -> setWindowCount (maximumVisibleBarsFor document)
            | None -> ()

        let showLoadedCoverage () =
            withLoadedCoverage (fun document timeline currentWindow projection ->
                    match RendererModel.tryViewAllCoverageIntent (maximumVisibleBarsFor document) projection with
                    | Some intent ->
                        intent.StartObservationOrdinal
                        |> Option.iter (fun start ->
                            sendOrQueueCoverageWindowAction
                                start
                                intent.ObservationCount
                                "Loaded coverage requested.")
                    | None -> setWindowCount (maximumVisibleBarsFor document)
                )

        let jumpToLoadedCoverageEdge edge =
            withLoadedCoverage (fun document timeline currentWindow projection ->
                match
                    RendererModel.tryLoadedCoverageEdgeIntent
                        edge
                        currentWindow.Count
                        (maximumVisibleBarsFor document)
                        projection
                with
                | Some intent ->
                    intent.StartObservationOrdinal
                    |> Option.iter (fun start ->
                        sendOrQueueCoverageWindowAction
                            start
                            intent.ObservationCount
                            (if edge = TaLoadedCoverageEdge.Start then "Loaded start requested." else "Loaded end requested."))
                | None -> setUiState { uiState.Value with Feedback = "Loaded coverage is unavailable." })

        let startNavigatorDrag
            (dragState: RuntimeState)
            (dragDocument: TaWorkspaceDocument)
            (dragPreparedData: TaPreparedRendererData)
            (dragCoverageProjection: TaLoadedCoverageProjection option)
            (navigatorRoot: Element)
            (rawEvent: Event) =
            if not (isNull navigatorRoot) then
                let event = rawEvent :?> MouseEvent
                let setDragDiagnostic name value =
                    navigatorRoot.SetAttribute(name, value)
                    if not (isNull chartStackElement) then chartStackElement.SetAttribute(name, value)
                setDragDiagnostic "data-drag-handler-invoked" "true"
                setDragDiagnostic "data-drag-mode" "pending"
                setDragDiagnostic "data-drag-last-delta" "0"
                setDragDiagnostic "data-drag-outcome" "started"

                if finishNavigatorDrag.IsSome then
                    setDragDiagnostic "data-drag-outcome" "already-active"
                elif not preparedRowsReady.Value || localViewportDisabled runtimeState.Value.Poll then
                    setDragDiagnostic "data-drag-outcome" "disabled"
                else
                    let bounds = navigatorRoot.GetBoundingClientRect()
                    let interactionSurface = navigatorRoot.QuerySelector("[data-testid='ta-overview-interaction-surface']")
                    let trackBounds =
                        if isNull interactionSurface then bounds
                        else interactionSurface.GetBoundingClientRect()
                    let trackWidth = trackBounds.Width
                    let trackLeft = trackBounds.Left
                    let localTotal =
                        RendererModel.referenceTimelineForDocumentPrepared dragDocument dragPreparedData
                        |> Array.length
                    let localCommitted =
                        RendererModel.resolveWindow options.MinimumVisibleBars (maximumVisibleBarsNow ()) localTotal uiState.Value.FollowLatest uiState.Value.Window
                    let publishedNavigatorDraft = draftWindow.Value
                    let publishedNavigatorRatios = navigatorSelectionRatiosOverride.Value
                    let publishedNavigatorTimes = navigatorBoundaryTimesOverride.Value
                    let loadedCoverageSnapshot =
                        dragCoverageProjection
                        |> Option.map (fun projection ->
                                dragDocument,
                                dragPreparedData,
                                RendererModel.referenceTimelineForDocumentPrepared dragDocument dragPreparedData,
                                projection,
                                ProjectionCommitGate.key dragState)
                    let residentSnapshotCurrent (snapshotKey: TaProjectionCommitKey) projection =
                        snapshotKey.Identity = runtimeState.Value.Identity
                        && (coverageProjection runtimeState.Value
                            |> Option.exists (RendererModel.residentGestureScopeMatches projection))
                    let capturedNavigatorTimeline =
                        loadedCoverageSnapshot
                        |> Option.bind (fun (_, _, _, projection, _) ->
                            RendererModel.tryOverviewTimeline projection
                            |> Option.filter (Array.isEmpty >> not)
                            |> Option.map (fun _ -> projection.OverviewAnchors |> Array.map _.EventTimeUtc))
                        |> Option.defaultWith (fun () -> RendererModel.referenceTimelineForDocumentPrepared dragDocument dragPreparedData)
                    let overviewDomain =
                        loadedCoverageSnapshot
                        |> Option.bind (fun (_, _, timeline, projection, _) ->
                            RendererModel.tryOverviewNavigatorGestureDomain projection timeline localCommitted)
                    let usesOverviewTimeline = overviewDomain.IsSome
                    let gestureDomain =
                        overviewDomain
                        |> Option.orElseWith (fun () ->
                            loadedCoverageSnapshot
                            |> Option.map (fun (_, _, timeline, projection, _) ->
                                RendererModel.resolveNavigatorGestureDomain
                                    options.MinimumVisibleBars
                                    (maximumVisibleBarsNow ())
                                    timeline.Length
                                    localCommitted
                                    residentNavigatorAuthority.Value
                                    projection))
                        |> Option.defaultValue
                            { DomainCount = localTotal
                              CommittedWindow = localCommitted
                              UsesResidentAuthority = false }
                    let total = gestureDomain.DomainCount
                    let gestureMinimum = if usesOverviewTimeline then 1 else options.MinimumVisibleBars
                    let gestureMaximum =
                        if usesOverviewTimeline then
                            loadedCoverageSnapshot
                            |> Option.map (fun (document, preparedData, timeline, projection, _) ->
                                RendererModel.overviewNavigatorMaximumCount (maximumVisibleBarsNow ()) document preparedData timeline projection)
                            |> Option.defaultValue total
                        else maximumVisibleBarsNow ()
                    let authoritativeCommitted = gestureDomain.CommittedWindow
                    let priorCommitted =
                        RendererModel.navigatorGestureBaseline
                            authoritativeCommitted
                            (if usesOverviewTimeline then None else renderedNavigatorDraft)
                            (if usesOverviewTimeline then None else publishedNavigatorDraft)
                    let pointerX = float event.ClientX - trackLeft
                    let renderedSelectionRatios =
                        match
                            Double.TryParse(navigatorRoot.GetAttribute("data-selection-left-ratio")),
                            Double.TryParse(navigatorRoot.GetAttribute("data-selection-right-ratio"))
                        with
                        | (true, left), (true, right) when left >= 0.0 && right >= left && right <= 1.0 -> Some(left, right)
                        | _ -> None
                    let ratios =
                        renderedSelectionRatios
                        |> Option.orElse navigatorSelectionRatiosOverride.Value
                        |> Option.defaultValue (RendererModel.selectionRatios total priorCommitted)
                    let committed =
                        if usesOverviewTimeline then
                            RendererModel.clampWindow 1 total total
                                { StartIndex=int(Math.Round(fst ratios * float total))
                                  Count=int(Math.Round((snd ratios-fst ratios) * float total)) }
                        else priorCommitted
                    // Overlapping SVG handle targets must not hide a narrow selection's move zone.
                    let resolvedDrag =
                        RendererModel.navigatorDragMode trackWidth 24.0 ratios pointerX
                    setDragDiagnostic "data-drag-runtime-document-revision" (string runtimeState.Value.DocumentRevision)
                    setDragDiagnostic "data-drag-runtime-data-revision" (string runtimeState.Value.DataRevision)
                    setDragDiagnostic "data-drag-prepared-reference-count" (string localTotal)
                    setDragDiagnostic "data-drag-local-start" (string localCommitted.StartIndex)
                    setDragDiagnostic "data-drag-local-count" (string localCommitted.Count)
                    setDragDiagnostic "data-drag-pointer-client-x" (string event.ClientX)
                    setDragDiagnostic "data-drag-track-left" (string trackLeft)
                    setDragDiagnostic "data-drag-track-width" (string trackWidth)
                    setDragDiagnostic "data-drag-pointer-x" (string pointerX)
                    setDragDiagnostic "data-drag-ratio-left" (string (fst ratios))
                    setDragDiagnostic "data-drag-ratio-right" (string (snd ratios))
                    setDragDiagnostic
                        "data-drag-ratio-source"
                        (if renderedSelectionRatios.IsSome then "rendered-selection"
                         elif navigatorSelectionRatiosOverride.Value.IsSome then "gesture-override"
                         else "committed-window")
                    setDragDiagnostic "data-drag-hit-source" "selection-geometry"
                    setDragDiagnostic
                        "data-drag-baseline-source"
                        (if renderedNavigatorDraft.IsSome then "rendered-draft"
                         elif publishedNavigatorDraft.IsSome then "published-draft"
                         else "authoritative")
                    setDragDiagnostic "data-drag-domain" (if usesOverviewTimeline then "overview-event-time" else "resident-local")
                    setDragDiagnostic "data-drag-domain-count" (string total)
                    setDragDiagnostic "data-drag-gesture-maximum" (string gestureMaximum)

                    match resolvedDrag with
                    | None ->
                        setDragDiagnostic "data-drag-mode" "none"
                        setDragDiagnostic "data-drag-outcome" "outside-selection"
                    | Some drag ->
                        setDragDiagnostic "data-drag-mode" drag
                        setDragDiagnostic "data-drag-outcome" "tracking"
                        activeNavigatorDragMode <- Some drag
                        event.PreventDefault()
                        event.StopPropagation()
                        activeNavigatorCursor <- Some "grabbing"
                        let frozenStartRatios = ratios
                        let frozenRatiosForDraft draft =
                            let ratioDelta delta =
                                if total <= 0 then 0.0
                                else float delta / float total
                            let committedEnd = committed.StartIndex + committed.Count
                            let draftEnd = draft.StartIndex + draft.Count
                            let clampRatio value = max 0.0 (min 1.0 value)
                            clampRatio (fst frozenStartRatios + ratioDelta (draft.StartIndex - committed.StartIndex)),
                            clampRatio (snd frozenStartRatios + ratioDelta (draftEnd - committedEnd))
                        navigatorSelectionRatiosOverride.Value <- Some(frozenRatiosForDraft committed)
                        navigatorBoundaryTimesOverride.Value <- RendererModel.selectionBoundaryTimes capturedNavigatorTimeline (frozenRatiosForDraft committed)
                        (navigatorRoot |> As<HTMLElement>).Style.SetProperty("cursor", "grabbing")
                        let startClientX =
                            RendererModel.navigatorDragAnchorClientX
                                trackLeft
                                trackWidth
                                ratios
                                drag
                                (float event.ClientX)
                        let frozenMoveSelectionBounds =
                            if drag = TaWindowDrag.Move then
                                Some(RendererModel.navigatorSelectionBounds trackWidth ratios)
                            else
                                None
                        let mutable latestRawDelta = 0
                        let mutable latestPointerX = pointerX
                        let mutable moveHandler: Action<Event> = null
                        let mutable upHandler: Action<Event> = null
                        let mutable cancelHandler: Action<Event> = null
                        let mutable finished = false
                        let mutable pendingDraft: TaVisibleWindow option = None
                        let mutable draftFrameScheduled = false

                        let publishDraftOnFrame () =
                            if not finished then
                                draftFrameScheduled <- false
                                setDragDiagnostic "data-drag-last-delta" (string latestRawDelta)
                                setDragDiagnostic "data-drag-outcome" "moving"
                                match pendingDraft with
                                | Some draft ->
                                    navigatorSelectionRatiosOverride.Value <- Some(frozenRatiosForDraft draft)
                                    navigatorBoundaryTimesOverride.Value <- RendererModel.selectionBoundaryTimes capturedNavigatorTimeline (frozenRatiosForDraft draft)
                                    if not usesOverviewTimeline then draftWindow.Value <- Some draft
                                | None -> ()

                        let scheduleDraft draft =
                            pendingDraft <- Some draft
                            if not draftFrameScheduled then
                                draftFrameScheduled <- true
                                JS.RequestAnimationFrame(fun _ -> publishDraftOnFrame ()) |> ignore

                        let pointerDraft (rawPointerEvent: Event) =
                            let mouse = rawPointerEvent :?> MouseEvent
                            latestPointerX <- float mouse.ClientX - trackLeft
                            let delta =
                                if trackWidth <= 0.0 || total <= 0 then 0
                                else
                                    RendererModel.navigatorGestureDeltaForDomain
                                        total
                                        ((float mouse.ClientX - startClientX) / trackWidth)
                            latestRawDelta <- delta
                            let draft =
                                RendererModel.previewWindowBounds gestureMinimum gestureMaximum total committed drag delta
                            match frozenMoveSelectionBounds with
                            | Some(selectionLeft, selectionWidth) ->
                                RendererModel.snapNavigatorMoveDraftToPhysicalEdges
                                    total
                                    drag
                                    trackWidth
                                    selectionLeft
                                    selectionWidth
                                    pointerX
                                    latestPointerX
                                    draft
                            | None -> draft

                        let cleanup () =
                            if not (isNull moveHandler) then JS.Document.RemoveEventListener("pointermove", moveHandler)
                            if not (isNull upHandler) then JS.Document.RemoveEventListener("pointerup", upHandler)
                            if not (isNull cancelHandler) then JS.Document.RemoveEventListener("pointercancel", cancelHandler)
                            let restoredCursor = if drag = TaWindowDrag.Move then "grab" else "ew-resize"
                            (navigatorRoot |> As<HTMLElement>).Style.SetProperty("cursor", restoredCursor)
                            JS.RequestAnimationFrame(fun _ ->
                                if not (isNull chartStackElement) then
                                    let currentNavigator = chartStackElement.QuerySelector("[data-testid='ta-overview-navigator']")
                                    if not (isNull currentNavigator) then
                                        (currentNavigator |> As<HTMLElement>).Style.SetProperty("cursor", restoredCursor))
                            |> ignore

                        let finish rawPointerEvent =
                            if not finished then
                                pendingDraft <- Some(pointerDraft rawPointerEvent)
                                finished <- true
                                finishNavigatorDrag <- None
                                activeNavigatorDragMode <- None
                                activeNavigatorCursor <- None
                                let hasResidentTrack =
                                    gestureDomain.UsesResidentAuthority
                                    || (loadedCoverageSnapshot
                                        |> Option.exists (fun (_, _, _, projection, _) -> projection.GlobalOverview.IsSome))
                                let boundaryDirection =
                                    RendererModel.navigatorGestureBoundaryDirection
                                        hasResidentTrack
                                        total
                                        committed
                                        drag
                                        latestRawDelta
                                        latestPointerX
                                        trackWidth
                                let preferPendingBoundary = gestureDomain.UsesResidentAuthority && boundaryDirection.IsSome
                                let draft =
                                    RendererModel.releaseNavigatorDraft
                                        committed
                                        preferPendingBoundary
                                        (if usesOverviewTimeline then None else renderedNavigatorDraft)
                                        (if usesOverviewTimeline then None else draftWindow.Value)
                                        pendingDraft
                                navigatorSelectionRatiosOverride.Value <- Some(frozenRatiosForDraft draft)
                                navigatorBoundaryTimesOverride.Value <- RendererModel.selectionBoundaryTimes capturedNavigatorTimeline (frozenRatiosForDraft draft)
                                if not usesOverviewTimeline then draftWindow.Value <- Some draft
                                let requestedStart = committed.StartIndex + latestRawDelta
                                setDragDiagnostic "data-drag-last-delta" (string latestRawDelta)
                                setDragDiagnostic "data-drag-committed-start" (string committed.StartIndex)
                                setDragDiagnostic "data-drag-draft-start" (string draft.StartIndex)
                                setDragDiagnostic "data-drag-requested-start" (string requestedStart)
                                let commitLocalDraft () =
                                    let followLatest, next =
                                        RendererModel.commitWindowBounds gestureMinimum gestureMaximum total draft
                                    let changed =
                                        next <> committed
                                        || (not gestureDomain.UsesResidentAuthority && followLatest <> uiState.Value.FollowLatest)
                                    if changed then
                                        match loadedCoverageSnapshot with
                                        | Some(document, preparedData, _, projection, snapshotKey) when usesOverviewTimeline ->
                                            if residentSnapshotCurrent snapshotKey projection && actionAllowed "visible-range-changed" then
                                                let previewed = setOverviewWindowFromPrepared document preparedData projection drag localCommitted.Count next
                                                setDragDiagnostic "data-drag-outcome" (if previewed then "commit-overview-local-preview" else "commit-overview-event-time")
                                            else rejectNavigatorDraft "The overview changed before this drag completed."
                                        | Some(_, _, timeline, projection, snapshotKey) when gestureDomain.UsesResidentAuthority ->
                                            if not (residentSnapshotCurrent snapshotKey projection) then
                                                setDragDiagnostic "data-drag-outcome" "stale-coverage-snapshot"
                                                draftWindow.Value <- None
                                            else
                                                match RendererModel.tryNavigatorGestureCoverageIntent gestureDomain projection next with
                                                | Some intent ->
                                                    match intent.StartObservationOrdinal with
                                                    | Some targetStart ->
                                                        let targetEnd = targetStart + int64 intent.ObservationCount
                                                        let activeStart = projection.ActiveDetail.StartObservationOrdinal
                                                        let activeCount = max 0 (min timeline.Length projection.ActiveDetail.ObservationCount)
                                                        let activeEnd = activeStart + int64 activeCount
                                                        if
                                                            (targetStart >= activeStart && targetEnd <= activeEnd)
                                                            || actionAllowed "visible-range-changed"
                                                        then
                                                            setDragDiagnostic "data-drag-outcome" "commit-resident"
                                                            navigatorCursorAfterRender <- Some(if drag = TaWindowDrag.Move then "grab" else "ew-resize")
                                                            draftWindow.Value <- Some next
                                                            sendOrQueueCoverageWindowAction
                                                                targetStart
                                                                intent.ObservationCount
                                                                "Resident viewport requested."
                                                        else
                                                            setDragDiagnostic "data-drag-outcome" "resident-action-disabled"
                                                            draftWindow.Value <- None
                                                    | None ->
                                                        setDragDiagnostic "data-drag-outcome" "invalid-resident-target"
                                                        draftWindow.Value <- None
                                                | None ->
                                                    setDragDiagnostic "data-drag-outcome" "invalid-resident-target"
                                                    draftWindow.Value <- None
                                        | Some(document, preparedData, _, projection, _) ->
                                            setDragDiagnostic "data-drag-outcome" "commit-local"
                                            navigatorCursorAfterRender <- Some(if drag = TaWindowDrag.Move then "grab" else "ew-resize")
                                            setNavigatorWindowFromPrepared document preparedData projection drag localCommitted.Count followLatest next
                                        | None ->
                                            setDragDiagnostic "data-drag-outcome" "commit-local"
                                            navigatorCursorAfterRender <- Some(if drag = TaWindowDrag.Move then "grab" else "ew-resize")
                                            setWindow followLatest next
                                    else
                                        setDragDiagnostic "data-drag-outcome" "no-change"
                                        if uiState.Value.PendingActionId.IsNone then
                                            settleVisibleRangeDraft ()

                                match boundaryDirection, loadedCoverageSnapshot with
                                | Some direction, Some(_, _, _, projection, snapshotKey)
                                    when gestureDomain.UsesResidentAuthority && projection.GlobalOverview.IsSome ->
                                    if residentSnapshotCurrent snapshotKey projection && actionAllowed "visible-range-changed" then
                                        match RendererModel.tryResidentAdjacentCoverageIntent direction (maximumVisibleBarsNow ()) committed projection with
                                        | Some intent ->
                                            match intent.StartObservationOrdinal with
                                            | Some targetStart ->
                                                setDragDiagnostic
                                                    "data-drag-outcome"
                                                    (if direction = PulseTrade.Comm.Spa.Dynamic.Renderer.TaCoverageDirection.Earlier then "request-earlier" else "request-later")
                                                draftWindow.Value <- Some draft
                                                sendOrQueueCoverageWindowAction targetStart intent.ObservationCount "Loaded coverage requested."
                                            | None -> draftWindow.Value <- None
                                        | None ->
                                            setDragDiagnostic "data-drag-outcome" "coverage-boundary"
                                            draftWindow.Value <- None
                                    else
                                        setDragDiagnostic "data-drag-outcome" "stale-coverage-snapshot"
                                        draftWindow.Value <- None
                                | Some direction, Some(_, _, _, projection, snapshotKey)
                                    when RendererModel.requiresNavigatorAdjacentEventRangeMaterialization projection
                                         && ProjectionCommitGate.sameProjectionKey (ProjectionCommitGate.key runtimeState.Value) snapshotKey
                                         && actionAllowed "visible-range-changed" ->
                                    setDragDiagnostic
                                        "data-drag-outcome"
                                        (if direction = PulseTrade.Comm.Spa.Dynamic.Renderer.TaCoverageDirection.Earlier then "request-earlier" else "request-later")
                                    if not usesOverviewTimeline then draftWindow.Value <- Some draft
                                    sendOrQueueNavigatorAdjacentCoverage
                                        direction
                                        (if usesOverviewTimeline then RendererModel.navigatorActiveEdgeDelta direction localTotal localCommitted else latestRawDelta)
                                        (if usesOverviewTimeline then localCommitted.Count else committed.Count)
                                        "Loaded coverage requested."
                                | Some _, Some(_, _, _, projection, snapshotKey)
                                    when projection.GlobalOverview.IsSome
                                         && ProjectionCommitGate.sameProjectionKey (ProjectionCommitGate.key runtimeState.Value) snapshotKey ->
                                    commitLocalDraft ()
                                | Some _, Some _ ->
                                    setDragDiagnostic "data-drag-outcome" "stale-coverage-snapshot"
                                    draftWindow.Value <- None
                                | _ -> commitLocalDraft ()
                                if draftWindow.Value.IsNone
                                   && not (usesOverviewTimeline && (pendingEventRangeSettlement.IsSome || queuedViewportIntent.IsSome || uiState.Value.PendingActionId.IsSome)) then
                                    clearNavigatorPreview ()
                                cleanup ()

                        moveHandler <-
                            Action<Event>(fun rawEvent -> pointerDraft rawEvent |> scheduleDraft)

                        upHandler <-
                            Action<Event>(finish)

                        cancelHandler <-
                            Action<Event>(fun _ ->
                                if not finished then
                                    finished <- true
                                    finishNavigatorDrag <- None
                                    activeNavigatorDragMode <- None
                                    activeNavigatorCursor <- None
                                    if not usesOverviewTimeline then draftWindow.Value <- publishedNavigatorDraft
                                    navigatorSelectionRatiosOverride.Value <- publishedNavigatorRatios
                                    navigatorBoundaryTimesOverride.Value <- publishedNavigatorTimes
                                    setDragDiagnostic "data-drag-outcome" "cancelled"
                                    cleanup ())

                        finishNavigatorDrag <- Some finish
                        setDragDiagnostic "data-drag-capture" "document"
                        JS.Document.AddEventListener("pointermove", moveHandler)
                        JS.Document.AddEventListener("pointerup", upHandler)
                        JS.Document.AddEventListener("pointercancel", cancelHandler)

        let finishNavigatorDragFromElement (event: Event) =
            event.PreventDefault()
            finishNavigatorDrag |> Option.iter (fun finish -> finish event)

        let startGlobalResidentDrag (navigatorRoot: Element) (rawEvent: Event) =
            if not (isNull navigatorRoot) then
                let event = rawEvent :?> MouseEvent
                navigatorRoot.SetAttribute("data-drag-outcome", "started")
                navigatorRoot.SetAttribute("data-drag-last-delta", "0")
                if
                    finishGlobalResidentDrag.IsSome
                    || pendingGlobalResidentIntent.IsSome
                    || globalImageReadOnly.Value
                    || commandsDisabledNow ()
                    || not preparedRowsReady.Value
                then
                    navigatorRoot.SetAttribute("data-drag-outcome", "disabled")
                else
                    let eventTarget: Element = JS.Get "target" rawEvent
                    let isMoveTarget =
                        not (isNull eventTarget)
                        && eventTarget.GetAttribute("data-window-drag-mode") = TaWindowDrag.Move
                    match runtimeState.Value.Document with
                    | Some document when isMoveTarget && actionAllowed "resident-coverage-changed" ->
                        match document.BaseRowId, readLoadedCoverage document.DefaultView runtimeState.Value.Data with
                        | Some baseRowId, Some projection ->
                            match projection.GlobalOverview, RendererModel.tryGlobalResidentWindow projection with
                            | Some overview, Some authoritativeCommitted ->
                                let bounds = navigatorRoot.GetBoundingClientRect()
                                let interactionSurface = navigatorRoot.QuerySelector("[data-testid='ta-overview-interaction-surface']")
                                let trackBounds =
                                    if isNull interactionSurface then bounds
                                    else interactionSurface.GetBoundingClientRect()
                                let trackWidth = trackBounds.Width
                                if trackWidth > 0.0 then
                                    let committed = globalResidentDraft.Value |> Option.defaultValue authoritativeCommitted
                                    event.PreventDefault()
                                    event.StopPropagation()
                                    navigatorRoot.SetAttribute("data-drag-outcome", "tracking")
                                    activeGlobalResidentCursor <- Some "grabbing"
                                    (navigatorRoot |> As<HTMLElement>).Style.SetProperty("cursor", "grabbing")
                                    let startClientX = event.ClientX
                                    let mutable latestDelta = 0L
                                    let mutable pendingDraft: TaResidentCoverageWindow option = None
                                    let mutable moveHandler: Action<Event> = null
                                    let mutable upHandler: Action<Event> = null
                                    let mutable cancelHandler: Action<Event> = null
                                    let mutable frameScheduled = false
                                    let mutable finished = false

                                    let publishDraft () =
                                        if not finished then
                                            frameScheduled <- false
                                            match pendingDraft with
                                            | Some draft ->
                                                globalResidentDraft.Value <- Some draft
                                                navigatorRoot.SetAttribute("data-drag-last-delta", string latestDelta)
                                                navigatorRoot.SetAttribute("data-drag-outcome", "moving")
                                            | None -> ()

                                    let scheduleDraft draft =
                                        pendingDraft <- Some draft
                                        if not frameScheduled then
                                            frameScheduled <- true
                                            JS.RequestAnimationFrame(fun _ -> publishDraft ()) |> ignore

                                    let cleanup () =
                                        if not (isNull moveHandler) then JS.Document.RemoveEventListener("pointermove", moveHandler)
                                        if not (isNull upHandler) then JS.Document.RemoveEventListener("pointerup", upHandler)
                                        if not (isNull cancelHandler) then JS.Document.RemoveEventListener("pointercancel", cancelHandler)
                                        finishGlobalResidentDrag <- None
                                        cancelGlobalResidentDrag <- None
                                        activeGlobalResidentCursor <- None
                                        (navigatorRoot |> As<HTMLElement>).Style.SetProperty("cursor", "grab")

                                    let cancel () =
                                        if not finished then
                                            finished <- true
                                            globalResidentDraft.Value <- None
                                            navigatorRoot.SetAttribute("data-drag-outcome", "cancelled")
                                            cleanup ()

                                    let finish () =
                                        if not finished then
                                            finished <- true
                                            let draft =
                                                pendingDraft
                                                |> Option.orElse globalResidentDraft.Value
                                                |> Option.defaultValue committed
                                            if draft = committed then
                                                globalResidentDraft.Value <- None
                                                navigatorRoot.SetAttribute("data-drag-outcome", "no-change")
                                            else
                                                match RendererModel.tryGlobalResidentRelocationIntent projection draft with
                                                | Some intent ->
                                                    beginLocalViewportIntent ()
                                                    let intentGeneration = viewportIntentGeneration
                                                    globalResidentDraft.Value <- Some draft
                                                    pendingGlobalResidentIntent <- Some intent
                                                    pendingGlobalResidentGeneration <- intentGeneration
                                                    navigatorRoot.SetAttribute("data-drag-outcome", "request-resident-relocation")
                                                    startActionWith
                                                        (SduiAction.ResidentCoverageChanged(currentCanvasId (), baseRowId, intent))
                                                        "Resident coverage relocation requested."
                                                        ignore
                                                        (fun () -> clearGlobalResidentIntent intentGeneration intent)
                                                | None ->
                                                    globalResidentDraft.Value <- None
                                                    navigatorRoot.SetAttribute("data-drag-outcome", "invalid-resident-draft")
                                            cleanup ()

                                    moveHandler <-
                                        Action<Event>(fun rawEvent ->
                                            let mouse = rawEvent :?> MouseEvent
                                            latestDelta <-
                                                RendererModel.globalResidentDragDelta
                                                    overview.TotalObservationCount
                                                    trackWidth
                                                    (float startClientX)
                                                    (float mouse.ClientX)
                                            RendererModel.previewGlobalResidentWindow
                                                overview.TotalObservationCount
                                                committed
                                                latestDelta
                                            |> scheduleDraft)
                                    upHandler <- Action<Event>(fun _ -> finish ())
                                    cancelHandler <- Action<Event>(fun _ -> cancel ())
                                    finishGlobalResidentDrag <- Some finish
                                    cancelGlobalResidentDrag <- Some cancel
                                    JS.Document.AddEventListener("pointermove", moveHandler)
                                    JS.Document.AddEventListener("pointerup", upHandler)
                                    JS.Document.AddEventListener("pointercancel", cancelHandler)
                                else
                                    navigatorRoot.SetAttribute("data-drag-outcome", "invalid-bounds")
                            | _ -> navigatorRoot.SetAttribute("data-drag-outcome", "missing-global-overview")
                        | _ -> navigatorRoot.SetAttribute("data-drag-outcome", "missing-global-authority")
                    | _ -> navigatorRoot.SetAttribute("data-drag-outcome", "outside-selection")

        let finishGlobalResidentDragFromElement (event: Event) =
            event.PreventDefault()
            finishGlobalResidentDrag |> Option.iter (fun finish -> finish ())

        let cursorElements selector =
            if isNull chartStackElement then [||]
            else
                let nodes = chartStackElement.QuerySelectorAll(selector)
                [| for index in 0 .. int nodes.Length - 1 do
                       yield nodes.Item(index) |> As<Element> |]

        let scopedElements (root: Element) selector =
            if isNull root then [||]
            else
                let nodes = root.QuerySelectorAll(selector)
                [| for index in 0 .. int nodes.Length - 1 do
                       yield nodes.Item(index) |> As<Element> |]

        let cursorPanelElements selector = scopedElements cursorPanelElement selector

        let rowLegendElements selector =
            latestRowLegendElements
            |> Array.collect (fun root -> scopedElements root selector)

        let setElementTextIfChanged value (element: Element) =
            if element.TextContent <> value then
                element.TextContent <- value
                true
            else
                false

        let setElementAttributeIfChanged name value (element: Element) =
            if element.GetAttribute(name) <> value then
                element.SetAttribute(name, value)
                true
            else
                false

        let removeElementAttributeIfPresent name (element: Element) =
            if element.HasAttribute(name) then
                element.RemoveAttribute(name)
                true
            else
                false

        let setElementHiddenIfChanged hidden (element: Element) =
            let html = element |> As<HTMLElement>
            let authoredDisplayAttribute = "data-ptcs-authored-display"
            let mutable styleChanged = false
            if hidden then
                if not (element.HasAttribute(authoredDisplayAttribute)) then
                    element.SetAttribute(authoredDisplayAttribute, html.Style.GetProperty("display"))
                if html.Style.GetProperty("display") <> "none" then
                    html.Style.SetProperty("display", "none")
                    styleChanged <- true
            elif element.HasAttribute(authoredDisplayAttribute) then
                let authoredDisplay = element.GetAttribute(authoredDisplayAttribute)
                if html.Style.GetProperty("display") <> authoredDisplay then
                    html.Style.SetProperty("display", authoredDisplay)
                    styleChanged <- true
                element.RemoveAttribute(authoredDisplayAttribute)
            if hidden then
                if not (element.HasAttribute("hidden")) then
                    element.SetAttribute("hidden", "hidden")
                    true
                else
                    styleChanged
            else
                removeElementAttributeIfPresent "hidden" element || styleChanged

        let setElementHidden hidden element = setElementHiddenIfChanged hidden element |> ignore

        let browserNowMs () = float (Date.Now())

        let applyVisibleCursorValues bounded =
            if not (isNull chartStackElement) then
                let totalStarted = browserNowMs ()
                let hint = cursorPanelElements "[data-ta-cursor-hint]" |> Array.tryHead
                let time = cursorPanelElements "[data-ta-cursor-time]" |> Array.tryHead
                let valueNodes = cursorPanelElements "[data-ta-cursor-value-index]"
                let legendValueNodes = rowLegendElements "[data-ta-row-value-index]"
                let rowTimeNodes = rowLegendElements "[data-ta-row-data-time='true']"
                let ofiBands = cursorElements "[data-ta-row-ofi-band='true']"
                let queryCompleted = browserNowMs ()
                let legendIndex =
                    match bounded with
                    | Some index -> Some index
                    | None when latestCursorTimestamps.Length > 0 -> Some(latestCursorTimestamps.Length - 1)
                    | None -> None

                let legendUpdates =
                    legendValueNodes
                    |> Array.mapi (fun valueIndex node ->
                        let traceIndex =
                            match Int32.TryParse(node.GetAttribute("data-ta-row-value-index")) with
                            | true, parsed -> parsed
                            | _ -> valueIndex
                        let rowId = node.GetAttribute("data-ta-row-value-row-id")
                        let nextValue =
                            legendIndex
                            |> Option.bind (fun index ->
                                match bounded with
                                | Some _ -> tryLegendValue latestLegendReaders rowId traceIndex index
                                | None -> tryLatestLegendValue latestLegendValueReaders rowId traceIndex)
                            |> Option.map _.Value
                            |> Option.defaultValue "Unavailable"
                        node, nextValue, if nextValue = "Unavailable" then "undefined" else "defined")

                let rowTimeUpdates =
                    rowTimeNodes
                    |> Array.map (fun node ->
                        let rowId = node.GetAttribute("data-ta-row-data-time-row-id")
                        let nextTime =
                            legendIndex
                            |> Option.bind (fun index ->
                                match bounded with
                                | Some _ -> tryRowPresentation latestLegendReaders rowId index
                                | None -> tryLatestRowPresentation latestLegendValueReaders rowId)
                            |> Option.map (fun value -> TaDisplayTimeFormatter.fullOrOriginal (displayTime.Current ()) value.Timestamp)
                            |> Option.defaultValue "Unavailable"
                        node, nextTime)

                let cursorTimeUpdate =
                    bounded
                    |> Option.map (fun index -> TaDisplayTimeFormatter.compactOrOriginal (displayTime.Current ()) latestCursorTimestamps[index])
                let cursorValueUpdates =
                    match bounded with
                    | None -> [||]
                    | Some index ->
                        valueNodes
                        |> Array.mapi (fun valueIndex node ->
                            let current = latestCursorReaders |> Array.tryItem valueIndex |> Option.bind (fun readCursor -> readCursor index)
                            node, current)
                let ofiUpdates =
                    ofiBands
                    |> Array.map (fun band ->
                        let rowId = band.GetAttribute("data-ta-row-ofi-row-id")
                        let items =
                            bounded
                            |> Option.bind (fun index -> latestMarkerCursorReaders |> Map.tryFind rowId |> Option.map (fun read -> read index))
                            |> Option.defaultValue [||]
                        band, items)
                let resolveCompleted = browserNowMs ()

                let mutable textWrites = 0
                let mutable attributeWrites = 0
                for node, nextValue, nextState in legendUpdates do
                    if setElementTextIfChanged nextValue node then textWrites <- textWrites + 1
                    if setElementAttributeIfChanged "data-value-state" nextState node then attributeWrites <- attributeWrites + 1
                    let colors = node.GetAttribute("data-legend-positive-color"), node.GetAttribute("data-legend-negative-color")
                    let nextColor = RendererModel.legendColorForValue colors nextValue
                    let token = node.ParentNode |> As<Element>
                    if not (isNull token) && setElementAttributeIfChanged "data-legend-current-color" nextColor node then
                        (token |> As<HTMLElement>).Style.SetProperty("color", nextColor)
                        attributeWrites <- attributeWrites + 1
                for node, nextTime in rowTimeUpdates do
                    if setElementTextIfChanged nextTime node then textWrites <- textWrites + 1
                match cursorTimeUpdate, time with
                | Some nextTime, Some node ->
                    if setElementTextIfChanged nextTime node then textWrites <- textWrites + 1
                    if setElementAttributeIfChanged "data-display-time-zone" (SduiDisplayTimeZone.id (displayTime.Current ())) node then attributeWrites <- attributeWrites + 1
                    match bounded with
                    | Some index ->
                        if setElementAttributeIfChanged "data-canonical-event-time" latestCursorTimestamps[index] node then attributeWrites <- attributeWrites + 1
                    | None -> ()
                | _ -> ()
                for node, current in cursorValueUpdates do
                    match current with
                    | Some value ->
                        if setElementTextIfChanged (value.Label + " " + value.Value) node then textWrites <- textWrites + 1
                        if setElementAttributeIfChanged "data-cursor-row" value.Label node then attributeWrites <- attributeWrites + 1
                    | None ->
                        if setElementTextIfChanged "" node then textWrites <- textWrites + 1
                        if removeElementAttributeIfPresent "data-cursor-row" node then attributeWrites <- attributeWrites + 1
                for band, items in ofiUpdates do
                    if setElementAttributeIfChanged "data-display-time-zone" (SduiDisplayTimeZone.id (displayTime.Current ())) band then attributeWrites <- attributeWrites + 1
                    if setElementAttributeIfChanged "data-marker-event-count" (string items.Length) band then attributeWrites <- attributeWrites + 1
                    match scopedElements band "[data-ta-row-ofi-empty='true']" |> Array.tryHead with
                    | Some node ->
                        let capabilityAvailable = band.GetAttribute("data-cursor-event-capability") = "available"
                        let nextState, nextText = if capabilityAvailable then "none", "" else "unavailable", ""
                        if setElementTextIfChanged nextText node then textWrites <- textWrites + 1
                        if setElementAttributeIfChanged "data-cursor-event-state" nextState node then attributeWrites <- attributeWrites + 1
                    | None -> ()
                    match bounded with
                    | Some index ->
                        if setElementAttributeIfChanged "data-cursor-slot" (string index) band then attributeWrites <- attributeWrites + 1
                        if setElementAttributeIfChanged "data-cursor-event-time" latestCursorTimestamps[index] band then attributeWrites <- attributeWrites + 1
                    | None ->
                        if removeElementAttributeIfPresent "data-cursor-slot" band then attributeWrites <- attributeWrites + 1
                        if removeElementAttributeIfPresent "data-cursor-event-time" band then attributeWrites <- attributeWrites + 1

                    let itemNodes = scopedElements band "[data-ta-row-ofi-item-index]"
                    for node in itemNodes do
                        let index =
                            match Int32.TryParse(node.GetAttribute("data-ta-row-ofi-item-index")) with
                            | true, parsed -> parsed
                            | _ -> -1
                        match items |> Array.tryItem index with
                        | Some item ->
                            let displayText = if item.Label = item.Category then item.Category else item.Category + ": " + item.Label
                            if setElementTextIfChanged displayText node then textWrites <- textWrites + 1
                            if setElementAttributeIfChanged "title" item.Tooltip node then attributeWrites <- attributeWrites + 1
                            if setElementAttributeIfChanged "data-marker-id" item.MarkerId node then attributeWrites <- attributeWrites + 1
                            if setElementAttributeIfChanged "data-marker-event-time" item.EventTimeUtc node then attributeWrites <- attributeWrites + 1
                            if setElementAttributeIfChanged "data-marker-color" item.Color node then attributeWrites <- attributeWrites + 1
                            if setElementAttributeIfChanged "data-cursor-event-id" item.MarkerId node then attributeWrites <- attributeWrites + 1
                            if setElementAttributeIfChanged "data-cursor-event-time" item.EventTimeUtc node then attributeWrites <- attributeWrites + 1
                            if setElementAttributeIfChanged "data-cursor-event-category" item.Category node then attributeWrites <- attributeWrites + 1
                            if setElementAttributeIfChanged "data-cursor-event-source-kind" item.SourceKind node then attributeWrites <- attributeWrites + 1
                            if setElementAttributeIfChanged "data-cursor-event-color" item.Color node then attributeWrites <- attributeWrites + 1
                        | None ->
                            if setElementTextIfChanged "" node then textWrites <- textWrites + 1
                            if removeElementAttributeIfPresent "title" node then attributeWrites <- attributeWrites + 1
                            if removeElementAttributeIfPresent "data-marker-id" node then attributeWrites <- attributeWrites + 1
                            if removeElementAttributeIfPresent "data-marker-event-time" node then attributeWrites <- attributeWrites + 1
                            if removeElementAttributeIfPresent "data-marker-color" node then attributeWrites <- attributeWrites + 1
                            if removeElementAttributeIfPresent "data-cursor-event-id" node then attributeWrites <- attributeWrites + 1
                            if removeElementAttributeIfPresent "data-cursor-event-time" node then attributeWrites <- attributeWrites + 1
                            if removeElementAttributeIfPresent "data-cursor-event-category" node then attributeWrites <- attributeWrites + 1
                            if removeElementAttributeIfPresent "data-cursor-event-source-kind" node then attributeWrites <- attributeWrites + 1
                            if removeElementAttributeIfPresent "data-cursor-event-color" node then attributeWrites <- attributeWrites + 1

                    let overflowNode = scopedElements band "[data-ta-row-ofi-overflow='true']" |> Array.tryHead
                    match overflowNode with
                    | Some node when items.Length > RendererModel.MarkerCursorItemBudget ->
                        let overflow = items |> Array.skip RendererModel.MarkerCursorItemBudget
                        if setElementTextIfChanged ("+" + string overflow.Length) node then textWrites <- textWrites + 1
                        let tooltip = overflow |> Array.truncate 8 |> Array.map _.Tooltip |> String.concat "\n---\n"
                        if setElementAttributeIfChanged "title" tooltip node then attributeWrites <- attributeWrites + 1
                    | Some node ->
                        if setElementTextIfChanged "" node then textWrites <- textWrites + 1
                        if removeElementAttributeIfPresent "title" node then attributeWrites <- attributeWrites + 1
                    | None -> ()
                let writeCompleted = browserNowMs ()

                let mutable visibilityWrites = 0
                match bounded with
                | None ->
                    hint |> Option.iter (fun node -> if setElementHiddenIfChanged false node then visibilityWrites <- visibilityWrites + 1)
                    time |> Option.iter (fun node -> if setElementHiddenIfChanged true node then visibilityWrites <- visibilityWrites + 1)
                    for node in valueNodes do
                        if setElementHiddenIfChanged true node then visibilityWrites <- visibilityWrites + 1
                | Some _ ->
                    hint |> Option.iter (fun node -> if setElementHiddenIfChanged true node then visibilityWrites <- visibilityWrites + 1)
                    time |> Option.iter (fun node -> if setElementHiddenIfChanged false node then visibilityWrites <- visibilityWrites + 1)
                    for node, current in cursorValueUpdates do
                        if setElementHiddenIfChanged current.IsNone node then visibilityWrites <- visibilityWrites + 1
                for band, items in ofiUpdates do
                    match scopedElements band "[data-ta-row-ofi-empty='true']" |> Array.tryHead with
                    | Some node ->
                        if setElementHiddenIfChanged (items.Length > 0) node then visibilityWrites <- visibilityWrites + 1
                    | None -> ()
                    let itemNodes = scopedElements band "[data-ta-row-ofi-item-index]"
                    for node in itemNodes do
                        let index =
                            match Int32.TryParse(node.GetAttribute("data-ta-row-ofi-item-index")) with
                            | true, parsed -> parsed
                            | _ -> -1
                        if setElementHiddenIfChanged (index < 0 || index >= items.Length) node then visibilityWrites <- visibilityWrites + 1
                    match scopedElements band "[data-ta-row-ofi-overflow='true']" |> Array.tryHead with
                    | Some node ->
                        if setElementHiddenIfChanged (items.Length <= RendererModel.MarkerCursorItemBudget) node then visibilityWrites <- visibilityWrites + 1
                    | None -> ()

                let visibilityCompleted = browserNowMs ()
                let queryMs = queryCompleted - totalStarted
                let resolveMs = resolveCompleted - queryCompleted
                let writeMs = writeCompleted - resolveCompleted
                let visibilityMs = visibilityCompleted - writeCompleted
                let totalMs = visibilityCompleted - totalStarted
                visibleValueTelemetrySequence <- visibleValueTelemetrySequence + 1
                visibleValueTelemetryMaxTotalMs <- max visibleValueTelemetryMaxTotalMs totalMs
                setElementAttributeIfChanged "data-visible-value-telemetry-sequence" (string visibleValueTelemetrySequence) chartStackElement |> ignore
                setElementAttributeIfChanged "data-visible-value-query-ms" (fixedText queryMs) chartStackElement |> ignore
                setElementAttributeIfChanged "data-visible-value-resolve-ms" (fixedText resolveMs) chartStackElement |> ignore
                setElementAttributeIfChanged "data-visible-value-write-ms" (fixedText writeMs) chartStackElement |> ignore
                setElementAttributeIfChanged "data-visible-value-visibility-ms" (fixedText visibilityMs) chartStackElement |> ignore
                setElementAttributeIfChanged "data-visible-value-total-ms" (fixedText totalMs) chartStackElement |> ignore
                setElementAttributeIfChanged "data-visible-value-max-total-ms" (fixedText visibleValueTelemetryMaxTotalMs) chartStackElement |> ignore
                setElementAttributeIfChanged "data-visible-value-text-writes" (string textWrites) chartStackElement |> ignore
                setElementAttributeIfChanged "data-visible-value-attribute-writes" (string attributeWrites) chartStackElement |> ignore
                setElementAttributeIfChanged "data-visible-value-visibility-writes" (string visibilityWrites) chartStackElement |> ignore
                setElementAttributeIfChanged "data-visible-value-node-count" (string (valueNodes.Length + legendValueNodes.Length + rowTimeNodes.Length + ofiBands.Length * (RendererModel.MarkerCursorItemBudget + 1) + hint.IsSome.GetHashCode() + time.IsSome.GetHashCode())) chartStackElement |> ignore
                let publicationCompleted = browserNowMs ()
                setElementAttributeIfChanged "data-visible-value-publication-ms" (fixedText (publicationCompleted - visibilityCompleted)) chartStackElement |> ignore

        refreshVisibleValues <- fun () -> applyVisibleCursorValues displayedCursorIndex

        let applyCursorIndex value =
            if not (isNull chartStackElement) then
                let bounded =
                    match mainPlotInteractionMode.Value with
                    | TaMainPlotInteractionMode.Resize -> None
                    | TaMainPlotInteractionMode.Cursor ->
                        value
                        |> Option.bind (fun index ->
                            if latestCursorTimestamps.Length = 0 then None
                            else Some(max 0 (min index (latestCursorTimestamps.Length - 1))))
                displayedCursorIndex <- bounded
                chartStackElement.SetAttribute("data-cursor-index", bounded |> Option.map string |> Option.defaultValue "")

                let crosshairs = cursorElements "[data-ta-shared-crosshair='true']"
                let rowCursorLabels = cursorElements "[data-ta-row-cursor-label='true']"
                match cursorPosition 1000.0 latestCursorTimestamps.Length bounded with
                | Some x ->
                    let xText = fixedText x
                    for line in crosshairs do
                        line.SetAttribute("x1", xText)
                        line.SetAttribute("x2", xText)
                        line.SetAttribute("visibility", "visible")
                    let labelLeftPercent = max 48.0 (min 952.0 x) / 10.0 |> fixedText
                    for group in rowCursorLabels do
                        let rowId = group.GetAttribute("data-ta-row-cursor-row-id")
                        let presentation = bounded |> Option.bind (tryRowPresentation latestLegendReaders rowId)
                        let dateText, timeText =
                            presentation
                            |> Option.map (fun value -> TaDisplayTimeFormatter.dateAndClockOrUnavailable (displayTime.Current ()) value.Timestamp)
                            |> Option.defaultValue ("Unavailable", "Unavailable")
                        let canonicalEventTime = presentation |> Option.map _.Timestamp |> Option.defaultValue ""
                        group.SetAttribute("style", rowCursorTagStyle labelLeftPercent true)
                        group.SetAttribute("data-display-time-zone", SduiDisplayTimeZone.id (displayTime.Current ()))
                        group.SetAttribute("data-canonical-event-time", canonicalEventTime)
                        let dateNode = group.QuerySelector("[data-ta-row-cursor-date='true']")
                        let timeNode = group.QuerySelector("[data-ta-row-cursor-clock='true']")
                        if not (isNull dateNode) then dateNode.TextContent <- dateText
                        if not (isNull timeNode) then timeNode.TextContent <- timeText
                | None ->
                    for line in crosshairs do line.SetAttribute("visibility", "hidden")
                    for group in rowCursorLabels do group.SetAttribute("style", rowCursorTagStyle "50" false)

                applyVisibleCursorValues bounded

        refreshDisplayTime <- fun () -> applyCursorIndex displayedCursorIndex

        let flushCursorFrame () =
            cursorFrameScheduled <- false
            match pendingCursorIndex with
            | Some value ->
                let requestedAtMs = pendingCursorRequestedAtMs
                pendingCursorIndex <- None
                applyCursorIndex value
                cursorRenderLatencySequence <- cursorRenderLatencySequence + 1
                if not (isNull chartStackElement) then
                    chartStackElement.SetAttribute("data-cursor-render-latency-sequence", string cursorRenderLatencySequence)
                    chartStackElement.SetAttribute("data-cursor-render-latency-ms", fixedText (max 0.0 (browserNowMs () - requestedAtMs)))
            | None -> ()

        let setCursorIndex value =
            pendingCursorIndex <- Some value
            pendingCursorRequestedAtMs <- browserNowMs ()
            if not cursorFrameScheduled then
                cursorFrameScheduled <- true
                JS.RequestAnimationFrame(fun _ -> flushCursorFrame ()) |> ignore

        let scheduleCursorGeometryRefresh () =
            JS.RequestAnimationFrame(fun _ -> setCursorIndex displayedCursorIndex) |> ignore

        let commitCursorIndex index =
            setCursorIndex (Some index)
            if cursorIndex.Value <> Some index then cursorIndex.Value <- Some index
            if actionAllowed "shared-cursor-changed" && not (commandsDisabledNow ()) then
                match runtimeState.Value.Document with
                | Some document ->
                    let timeline = RendererModel.referenceTimelineForDocumentPrepared document latestPreparedData
                    let visible = resolvedWindow uiState.Value |> fun window -> RendererModel.selectWindow window timeline
                    match document.BaseRowId with
                    | Some baseRowId when index >= 0 && index < visible.Length ->
                        startAction
                            (SduiAction.SharedCursorChanged(
                                currentCanvasId (),
                                { BaseRowId = baseRowId
                                  EventTimeUtc = visible[index] }))
                            "Shared cursor synchronized."
                            ignore
                    | _ -> ()
                | None -> ()

        let publishPointActivation (target: Element) state baseRowId hit candidates =
            TaPointActivation.tryCreateV2 projectionCommitGate.LastCommitted state baseRowId hit candidates
            |> Option.iter (fun receipt ->
                if not (isNull chartStackElement) then
                    chartStackElement.SetAttribute("data-ptcs-ta-point-schema-v2", receipt.Schema)
                    chartStackElement.SetAttribute("data-ptcs-ta-point-scale-key", receipt.ScaleKey)
                    chartStackElement.SetAttribute("data-ptcs-ta-point-same-timestamp-count", string receipt.SameTimestampSeries.Length)
                let activationEvent = As<CustomEvent>(JS.Document.CreateEvent("CustomEvent"))
                activationEvent.InitCustomEvent(TaPointActivation.EventNameV2, true, false, box receipt)
                target.DispatchEvent(As<Event> activationEvent) |> ignore)
            TaPointActivation.tryCreate projectionCommitGate.LastCommitted state baseRowId hit
            |> Option.iter (fun receipt ->
                if not (isNull chartStackElement) then
                    chartStackElement.SetAttribute("data-ptcs-ta-point-schema", receipt.Schema)
                    chartStackElement.SetAttribute("data-ptcs-ta-point-row-id", receipt.RowId)
                    chartStackElement.SetAttribute("data-ptcs-ta-point-trace-id", receipt.TraceId)
                    chartStackElement.SetAttribute("data-ptcs-ta-point-data-ref", receipt.DataRef)
                    chartStackElement.SetAttribute("data-ptcs-ta-point-event-time", receipt.EventTimeUtc)
                    chartStackElement.SetAttribute("data-ptcs-ta-point-trace-kind", receipt.TraceKind)
                    chartStackElement.SetAttribute("data-ptcs-ta-point-component", receipt.Component)
                let activationEvent = As<CustomEvent>(JS.Document.CreateEvent("CustomEvent"))
                activationEvent.InitCustomEvent(TaPointActivation.EventName, true, false, box receipt)
                target.DispatchEvent(As<Event> activationEvent) |> ignore)

        let selectedEditorSchema () =
            editorSchemasNow () |> Array.tryFind (fun schema -> schema.TemplateKey = selectedTemplate.Value)

        let resetEditorFor templateKey =
            selectedTemplate.Value <- templateKey
            editorValues.Value <-
                editorSchemasNow ()
                |> Array.tryFind (fun schema -> schema.TemplateKey = templateKey)
                |> Option.map RendererModel.initialEditorInputs
                |> Option.defaultValue [||]

        let forceCloseRowEditor () =
            editingRowId <- None
            pendingEditorMutation <- None
            setUiState { uiState.Value with AddRowOpen = false }

        let closeRowEditor () =
            if uiState.Value.PendingActionId.IsNone then forceCloseRowEditor ()

        let openNewRowEditor () =
            editingRowId <- None
            match editorSchemasNow () |> Array.tryHead with
            | Some schema -> resetEditorFor schema.TemplateKey
            | None -> ()
            setUiState { uiState.Value with AddRowOpen = true; Feedback = "" }

        let openRowEditor row =
            match TaRowEditorBinding.tryResolve (editorSchemasNow ()) row with
            | Ok(Some(schema, values)) ->
                editingRowId <- Some row.RowId
                selectedTemplate.Value <- schema.TemplateKey
                editorValues.Value <- values
                setUiState { uiState.Value with AddRowOpen = true; Feedback = "" }
            | Ok None -> ()
            | Error _ ->
                editingRowId <- None
                setUiState
                    { uiState.Value with
                        AddRowOpen = false
                        Feedback = "This row's editor metadata is invalid; the row remains read-only." }

        let completeEditorMutation identity (document: TaWorkspaceDocument) documentRevision =
            match pendingEditorMutation with
            | Some pending ->
                match EditorMutationGate.completedFeedback pending identity document documentRevision with
                | Some feedback ->
                    forceCloseRowEditor ()
                    setUiState { uiState.Value with Feedback = feedback }
                | None -> ()
            | _ -> ()

        let editorTestId (path: string) =
            "ta-editor-" + path.Replace(".", "-").Replace("[", "-").Replace("]", "")

        let setEditorScalar path value =
            editorValues.Value <- RendererModel.setEditorInput { Path = path; Value = value } editorValues.Value

        let removeEditorScalar path =
            editorValues.Value <- editorValues.Value |> Array.filter (fun current -> current.Path <> path)

        let scalarText path =
            RendererModel.tryEditorInput path editorValues.Value
            |> Option.map RendererModel.editorScalarText
            |> Option.defaultValue ""

        let scalarEditor path labelText required kind =
            let caption = if required then labelText + " *" else labelText
            let shell control =
                label [ attr.style "display:flex; flex-direction:column; gap:3px; min-width:0; font-size:10px; color:#60738b;" ] [
                    text caption
                    control
                ] :> Doc

            match kind with
            | EditorValueKind.Text ->
                inputText (editorTestId path) labelText (scalarText path) (fun value -> setEditorScalar path (EditorScalarValue.Text value))
                |> shell
            | EditorValueKind.Integer(minimum, maximum) ->
                let attrs =
                    [ Attr.Create "data-testid" (editorTestId path)
                      attr.``type`` "number"
                      attr.value (scalarText path)
                      Attr.Create "step" "1"
                      attr.style "height:30px; min-width:0; width:100%; border:1px solid #b9c6d8; border-radius:4px; background:#fff; color:#142033; padding:4px 7px; box-sizing:border-box; font-size:12px;"
                      on.afterRender (fun node ->
                          let input = node |> As<HTMLInputElement>
                          input.AddEventListener("input", fun () ->
                              match Int64.TryParse input.Value with
                              | true, value -> setEditorScalar path (EditorScalarValue.Number(float value))
                              | _ -> removeEditorScalar path))
                      match minimum with Some value -> Attr.Create "min" (string value) | None -> Attr.Empty
                      match maximum with Some value -> Attr.Create "max" (string value) | None -> Attr.Empty ]
                element "input" attrs [] |> shell
            | EditorValueKind.Decimal(minimum, maximum) ->
                let attrs =
                    [ Attr.Create "data-testid" (editorTestId path)
                      attr.``type`` "number"
                      attr.value (scalarText path)
                      Attr.Create "step" "any"
                      attr.style "height:30px; min-width:0; width:100%; border:1px solid #b9c6d8; border-radius:4px; background:#fff; color:#142033; padding:4px 7px; box-sizing:border-box; font-size:12px;"
                      on.afterRender (fun node ->
                          let input = node |> As<HTMLInputElement>
                          input.AddEventListener("input", fun () ->
                              match Double.TryParse input.Value with
                              | true, value -> setEditorScalar path (EditorScalarValue.Number value)
                              | _ -> removeEditorScalar path))
                      match minimum with Some value -> Attr.Create "min" (fixedText value) | None -> Attr.Empty
                      match maximum with Some value -> Attr.Create "max" (fixedText value) | None -> Attr.Empty ]
                element "input" attrs [] |> shell
            | EditorValueKind.Boolean ->
                let isChecked =
                    match RendererModel.tryEditorInput path editorValues.Value with
                    | Some(EditorScalarValue.Bool value) -> value
                    | _ -> false
                label [ attr.style "display:flex; align-items:center; gap:6px; min-height:30px; font-size:11px; color:#40536d;" ] [
                    element "input" [
                        Attr.Create "data-testid" (editorTestId path)
                        attr.``type`` "checkbox"
                        if isChecked then Attr.Create "checked" "checked"
                        on.afterRender (fun node ->
                            let input = node |> As<HTMLInputElement>
                            input.AddEventListener("change", fun () -> setEditorScalar path (EditorScalarValue.Bool input.Checked)))
                    ] []
                    text caption
                ] :> Doc
            | EditorValueKind.Choice choices ->
                let selectedKey =
                    choices
                    |> Array.tryFind (fun choice ->
                        RendererModel.tryEditorInput path editorValues.Value
                        |> Option.exists (fun current -> RendererModel.editorScalarEqualsSdui current choice.Value))
                    |> Option.map _.Key
                    |> Option.defaultValue ""
                selectInput (editorTestId path) selectedKey (choices |> Array.map (fun choice -> choice.Key, choice.Label) |> Array.toList) (fun key ->
                    choices
                    |> Array.tryFind (fun choice -> choice.Key = key)
                    |> Option.bind (fun choice ->
                        match choice.Value with
                        | SduiValue.Text value -> Some(EditorScalarValue.Text value)
                        | SduiValue.Number value -> Some(EditorScalarValue.Number value)
                        | SduiValue.Bool value -> Some(EditorScalarValue.Bool value)
                        | _ -> None)
                    |> Option.iter (setEditorScalar path))
                |> shell
            | EditorValueKind.Scale scaleKeys ->
                selectInput (editorTestId path) (scalarText path) (scaleKeys |> Array.map (fun value -> value, value) |> Array.toList) (fun value -> setEditorScalar path (EditorScalarValue.Text value))
                |> shell
            | _ -> Doc.Empty

        let rec editorKind path labelText required kind =
            match kind with
            | EditorValueKind.Group fields ->
                fieldset [ attr.style "min-width:0; margin:0; padding:7px; border:1px solid #cbd6e5; border-radius:5px;" ] [
                    legend [ attr.style "padding:0 4px; font-size:11px; color:#40536d;" ] [ text labelText ]
                    div [ attr.style "display:grid; grid-template-columns:repeat(auto-fit,minmax(130px,1fr)); gap:7px; min-width:0;" ] [
                        for field in fields do
                            yield editorKind ($"{path}.{field.Key}") field.Label field.Required field.Kind
                    ]
                ] :> Doc
            | EditorValueKind.List(itemKind, _, maximum) ->
                let indexesView =
                    editorValues.View
                    |> View.Map (RendererModel.listIndexes path)
                    |> View.MapCachedBy (=) id

                div [ attr.style "display:flex; flex-direction:column; gap:5px; min-width:0;" ] [
                    span [ attr.style "font-size:10px; color:#60738b;" ] [ text (if required then labelText + " *" else labelText) ]
                    indexesView
                    |> View.Map (fun indexes ->
                        div [ Attr.Create "data-testid" (editorTestId path + "-items"); attr.style "display:flex; flex-direction:column; gap:5px;" ] [
                            for position, index in indexes |> Array.indexed do
                                let itemPath = $"{path}[{index}]"
                                yield div [ attr.style "display:grid; grid-template-columns:auto minmax(0,1fr); gap:5px; align-items:end;" ] [
                                    div [ attr.style "display:flex; align-items:center; gap:3px; height:30px;" ] [
                                        compactButton (editorTestId itemPath + "-up") "↑" "Move item up" (fun () ->
                                            if position > 0 then editorValues.Value <- RendererModel.moveListItem path index indexes[position - 1] editorValues.Value)
                                        compactButton (editorTestId itemPath + "-down") "↓" "Move item down" (fun () ->
                                            if position < indexes.Length - 1 then editorValues.Value <- RendererModel.moveListItem path index indexes[position + 1] editorValues.Value)
                                        compactButton (editorTestId itemPath + "-remove") "×" "Remove item" (fun () ->
                                            editorValues.Value <- RendererModel.removeListItem path index editorValues.Value)
                                    ]
                                    editorKind itemPath $"Item {position + 1}" true itemKind
                                ]
                        ] :> Doc)
                    |> Doc.EmbedView
                    compactButton (editorTestId path + "-add") "+ Add" ("Add " + labelText) (fun () ->
                        let count = RendererModel.listIndexes path editorValues.Value |> Array.length
                        match maximum with
                        | Some limit when count >= limit -> setUiState { uiState.Value with Feedback = $"{labelText} allows at most {limit} item(s)." }
                        | _ -> editorValues.Value <- RendererModel.addListItem path itemKind editorValues.Value)
                ] :> Doc
            | scalar -> scalarEditor path labelText required scalar

        let genericEditor () =
            div [ Attr.Create "data-testid" "ta-generic-row-editor"; attr.style "display:flex; flex-direction:column; gap:7px; min-width:0;" ] [
                label [ attr.style "display:flex; flex-direction:column; gap:2px; min-width:0; font-size:10px; color:#60738b;" ] [
                    text "Template"
                    selectInput "ta-editor-template" selectedTemplate.Value (editorSchemasNow () |> Array.map (fun schema -> schema.TemplateKey, schema.DisplayName) |> Array.toList) resetEditorFor
                ]
                selectedTemplate.View
                |> View.Map (fun templateKey ->
                    match editorSchemasNow () |> Array.tryFind (fun schema -> schema.TemplateKey = templateKey) with
                    | None -> div [ attr.style "font-size:11px; color:#9a2f2f;" ] [ text "Template schema is unavailable." ] :> Doc
                    | Some schema ->
                        div [ attr.style "display:grid; grid-template-columns:repeat(auto-fit,minmax(150px,1fr)); gap:7px; min-width:0;" ] [
                            for field in schema.Fields do
                                yield editorKind field.Key field.Label field.Required field.Kind
                        ] :> Doc)
                |> Doc.EmbedView
            ]

        let rec submitQuery query intentGeneration =
            queryInFlight <- true
            let baselineDataRevision = runtimeState.Value.DataRevision
            let baselineQueryGeneration =
                coverageProjection runtimeState.Value
                |> Option.map _.QueryGeneration
                |> Option.defaultValue -1L
            let applyAcceptedQuery () =
                pendingQueryViewportSettlement <-
                    Some
                        { Query = query
                          IntentGeneration = intentGeneration
                          BaselineDataRevision = baselineDataRevision
                          BaselineQueryGeneration = baselineQueryGeneration }
                setQueryViewportSettlementDiagnostics
                    { Pending = true
                      Outcome = "accepted-pending"
                      IntentGeneration = Some intentGeneration
                      LatestGeneration = Some querySelectionGeneration
                      BaselineDataRevision = Some baselineDataRevision
                      BaselineQueryGeneration = Some baselineQueryGeneration
                      CurrentDataRevision = None
                      CurrentQueryGeneration = None
                      Selection = None
                      Applied = None }
                let committedState, committedPreparedData = shellPreparedFrame.Value
                settlePendingQueryViewportFor committedState committedPreparedData
                |> Option.bind id
            let dispatchLatestQueuedQuery () =
                queryInFlight <- false
                match queuedQuery with
                | Some(nextQuery, nextGeneration) ->
                    queuedQuery <- None
                    submitQuery nextQuery nextGeneration
                | None -> ()

            startActionWithFeedback
                (SduiAction.ChangeTaQuery(currentCanvasId (), query))
                "Query accepted."
                applyAcceptedQuery
                (fun () ->
                    pendingQueryViewportSettlement <- None
                    setQueryViewportSettlementDiagnostics
                        { queryViewportSettlementDiagnostics with
                            Pending = false
                            Outcome = "rejected"
                            Selection = None
                            Applied = None })
                dispatchLatestQueuedQuery

        let applyQuery () =
            let parsedInterval =
                match Int32.TryParse intervalDraft with
                | true, value when value > 0 -> Some value
                | _ -> None

            let query =
                { SourceId = None
                  Instrument = if String.IsNullOrWhiteSpace instrumentDraft then None else Some instrumentDraft
                  IntervalMinutes = parsedInterval
                  FromUtc = if String.IsNullOrWhiteSpace fromDateDraft then None else Some fromDateDraft
                  ToUtcExclusive = if String.IsNullOrWhiteSpace toDateDraft then None else Some toDateDraft
                  IncludePartial = Some true }

            if not (remoteDisabled runtimeState.Value.Poll) then
                querySelectionGeneration <- querySelectionGeneration + 1
                pendingQueryViewportSettlement <- None
                let intentGeneration = querySelectionGeneration
                if queryInFlight then
                    queuedQuery <- Some(query, intentGeneration)
                    setUiState { uiState.Value with Feedback = "A newer query is queued and will supersede the pending viewport selection." }
                elif uiState.Value.PendingActionId.IsSome then
                    setUiState { uiState.Value with Feedback = "action-in-flight: wait for the pending action result." }
                else
                    submitQuery query intentGeneration

        let addLegacyRow () =
            let kind =
                match addKind.Value with
                | "Volume" -> TaRowKind.Volume
                | "Dmi" -> TaRowKind.Dmi
                | "Adx" -> TaRowKind.Adx
                | "Macd" -> TaRowKind.Macd
                | "HeikinAshi" -> TaRowKind.HeikinAshi
                | _ -> TaRowKind.Sma

            let positive fieldName (textValue: string) : Result<int, string> =
                match Int32.TryParse textValue with
                | true, value when value > 0 -> Result.Ok value
                | _ -> Result.Error(fieldName + " must be a positive integer.")

            let optionsResult: Result<Map<string, SduiValue>, string> =
                match kind with
                | TaRowKind.Sma
                | TaRowKind.Dmi ->
                    positive "Period" addPeriod.Value
                    |> Result.map (fun value -> Map [ "period", SduiValue.Number(float value) ])
                | TaRowKind.Adx ->
                    match positive "DI period" addDiPeriod.Value, positive "ADX period" addAdxPeriod.Value with
                    | Ok diPeriod, Ok adxPeriod ->
                        Ok(Map [ "diPeriod", SduiValue.Number(float diPeriod); "adxPeriod", SduiValue.Number(float adxPeriod) ])
                    | Result.Error message, _
                    | _, Result.Error message -> Result.Error message
                | TaRowKind.Macd ->
                    match positive "Fast period" addFastPeriod.Value, positive "Slow period" addSlowPeriod.Value, positive "Signal period" addSignalPeriod.Value with
                    | Ok fast, Ok slow, Ok signal when fast < slow ->
                        Ok(Map [ "fastPeriod", SduiValue.Number(float fast); "slowPeriod", SduiValue.Number(float slow); "signalPeriod", SduiValue.Number(float signal) ])
                    | Ok _, Ok _, Ok _ -> Result.Error "MACD fast period must be smaller than slow period."
                    | Result.Error message, _, _
                    | _, Result.Error message, _
                    | _, _, Result.Error message -> Result.Error message
                | _ -> Result.Ok Map.empty

            match optionsResult with
            | Result.Error message -> setUiState { uiState.Value with Feedback = message }
            | Ok rowOptions ->
                addRowSequence <- addRowSequence + 1
                let rowId = "row-" + addKind.Value.ToLower() + "-" + string addRowSequence
                let dataRef =
                    if String.IsNullOrWhiteSpace addDataRef.Value then "series." + rowId
                    else addDataRef.Value.Trim()
                let spec =
                    { RowId = rowId
                      Kind = kind
                      DataRef = dataRef
                      HeightWeight = 1.0
                      Visible = true
                      Options = rowOptions
                      Traces = [||] }

                pendingAddRowId <- Some rowId
                startAction (SduiAction.AddTaRow(currentCanvasId (), spec)) "Row accepted." ignore

        let addRow () =
            match selectedEditorSchema () with
            | None -> addLegacyRow ()
            | Some schema ->
                let errors = RendererModel.validateEditorSubmission schema editorValues.Value
                if errors.Length > 0 then
                    setUiState { uiState.Value with Feedback = String.concat " " errors }
                else
                    let currentRows =
                        runtimeState.Value.Document
                        |> Option.map _.Rows
                        |> Option.defaultValue [||]
                    let binding =
                        { TemplateKey = schema.TemplateKey
                          Values = Array.copy editorValues.Value }
                    let action =
                        match editingRowId with
                        | Some _ -> Ok(SduiAction.ApplyTemplate(currentCanvasId (), editingRowId, schema.TemplateKey, editorValues.Value))
                        | None ->
                            match Int32.TryParse intervalDraft with
                            | false,_ -> Result.Error "Choose a valid indicator interval."
                            | true,minutes when minutes<=0 -> Result.Error "Choose a positive indicator interval."
                            | true,minutes ->
                                let rec nextRowId () =
                                    addRowSequence<-addRowSequence+1
                                    let id="row-"+schema.TemplateKey.ToLower()+"-"+string addRowSequence
                                    if currentRows |> Array.exists(fun row -> row.RowId=id) then nextRowId () else id
                                let rowId=nextRowId ()
                                let kind=match schema.TemplateKey with "SMA_SET" -> TaRowKind.Sma | "MACD" -> TaRowKind.Macd | "DMI_ADX" -> TaRowKind.Adx | _ -> TaRowKind.HeikinAshi
                                let row:TaRowSpec =
                                    { RowId=rowId; Kind=kind; DataRef="series."+rowId; HeightWeight=1.0; Visible=true
                                      Options=Map.ofList ["scaleMinutes",SduiValue.Number(float minutes)]; Traces=[||] }
                                TaRowEditorBinding.attach binding row
                                |> Result.mapError(fun issues -> issues |> List.map _.Message |> String.concat "; ")
                                |> Result.map(fun row -> SduiAction.AddTaRow(currentCanvasId (),row))
                    match action with
                    | Error message -> setUiState {uiState.Value with Feedback=message}
                    | Ok action ->
                        let pending =
                            runtimeState.Value.Identity,
                            runtimeState.Value.DocumentRevision,
                            editingRowId,
                            currentRows |> Array.map _.RowId |> Set.ofArray,
                            binding
                        pendingEditorMutation <- Some pending
                        startActionWithFeedback
                            action
                            (schema.DisplayName + " accepted; awaiting authoritative document.")
                            (fun () ->
                                let current = runtimeState.Value
                                current.Document
                                |> Option.bind (fun document ->
                                    EditorMutationGate.completedFeedback pending current.Identity document current.DocumentRevision))
                            (fun () -> pendingEditorMutation <- None)
                            ignore

        let viewportControls (document: TaWorkspaceDocument) =
            let currentViewport =
                View.Map3
                    (fun ui (_, prepared) retainedAuthority ->
                        let referenceLength =
                            RendererModel.referenceTimelineForDocumentPrepared document prepared
                            |> Array.length
                        let maximumVisibleBars = maximumVisibleBarsFor document
                        let currentWindow =
                            RendererModel.resolveWindow
                                options.MinimumVisibleBars
                                maximumVisibleBars
                                referenceLength
                                ui.FollowLatest
                                ui.Window
                        let loadedObservationCount, globalCurrentWindow =
                            readLoadedCoverage document.DefaultView prepared.RawData
                            |> Option.bind (
                                RendererModel.coverageNavigatorWindowWithAuthority
                                    referenceLength
                                    currentWindow
                                    retainedAuthority)
                            |> Option.map (fun (_, total, globalWindow) -> total, globalWindow)
                            |> Option.defaultValue (referenceLength, currentWindow)
                        referenceLength, maximumVisibleBars, loadedObservationCount, globalCurrentWindow)
                    uiState.View
                    shellPreparedFrame.View
                    residentNavigatorAuthority.View

            div [
                Attr.Create "data-testid" "ta-viewport-panel"
                attr.style "display:grid; grid-template-columns:minmax(220px,1fr) auto; gap:6px 10px; align-items:center; margin:0 12px; padding:8px; border-bottom:1px solid #d4deea; background:#f8fafc;"
            ] [
                span [
                    Attr.Create "data-testid" "ta-viewport-range"
                    attr.style "font-family:Consolas,monospace; font-size:11px; color:#344a65; white-space:nowrap;"
                ] [
                    View.Map2
                        (fun (currentReferenceLength, _, loadedObservationCount, globalCurrentWindow) draft ->
                            let rangeText prefix window =
                                let startIndex = if window.Count = 0 then 0 else window.StartIndex + 1
                                let endIndex = window.StartIndex + window.Count
                                $"Loaded {loadedObservationCount} bars · {prefix} {startIndex}-{endIndex}"
                            match draft with
                            | None -> rangeText "Viewing" globalCurrentWindow
                            | Some preview ->
                                rangeText "Preview" preview + " · release to render"
                            |> fun value ->
                                span [
                                    Attr.Create "data-rendered-preview-start" (draft |> Option.map _.StartIndex |> Option.map string |> Option.defaultValue "")
                                    Attr.Create "data-rendered-preview-count" (draft |> Option.map _.Count |> Option.map string |> Option.defaultValue "")
                                    on.afterRender (fun _ -> renderedNavigatorDraft <- draft)
                                ] [ text value ] :> Doc)
                        currentViewport
                        draftWindow.View
                    |> Doc.EmbedView
                ]
                currentViewport
                |> View.Map (fun (_, maximumVisibleBars, loadedObservationCount, _) ->
                    let capped = min loadedObservationCount maximumVisibleBars
                    let label = if loadedObservationCount > maximumVisibleBars then "Max " + string maximumVisibleBars else "All"
                    div [ Attr.Create "data-testid" "ta-viewport-presets"; attr.style "display:flex; gap:4px; align-items:center;" ] [
                        compactButton "ta-jump-loaded-start" "|←" "Jump to the first loaded bars" (fun () -> jumpToLoadedCoverageEdge TaLoadedCoverageEdge.Start)
                        compactButton "ta-view-48" "48" "Show latest 48 bars" (fun () -> setWindowCount 48)
                        compactButton "ta-view-200" "200" "Show latest 200 bars" (fun () -> setWindowCount 200)
                        compactButton "ta-view-all" label ("Show up to " + string capped + " loaded bars") showLoadedCoverage
                        compactButton "ta-jump-loaded-end" "→|" "Jump to the latest loaded bars" (fun () -> jumpToLoadedCoverageEdge TaLoadedCoverageEdge.End)
                    ] :> Doc)
                |> Doc.EmbedView
            ]

        let emptyViewportControls () =
            let disabled = View.Const true
            let preset testId label title = compactRemoteButton testId label title disabled (fun () -> true) ignore
            div [
                Attr.Create "data-testid" "ta-viewport-panel"
                attr.style "display:grid; grid-template-columns:minmax(220px,1fr) auto; gap:6px 10px; align-items:center; margin:0 12px; padding:8px; border-bottom:1px solid #d4deea; background:#f8fafc;"
            ] [
                span [ Attr.Create "data-testid" "ta-viewport-range"; attr.style "font-family:Consolas,monospace; font-size:11px; color:#344a65; white-space:nowrap;" ] [ text "Waiting for workspace data" ]
                div [ Attr.Create "data-testid" "ta-viewport-presets"; attr.style "display:flex; gap:4px; align-items:center;" ] [
                    preset "ta-jump-loaded-start" "|←" "Jump to the first loaded bars"
                    preset "ta-view-48" "48" "Show latest 48 bars"
                    preset "ta-view-200" "200" "Show latest 200 bars"
                    preset "ta-view-all" "All" "Show loaded bars"
                    preset "ta-jump-loaded-end" "→|" "Jump to the latest loaded bars"
                ]
            ]

        let renderChrome (state: RuntimeState) =
            let pending = RendererModel.workspaceBootstrapPresentation state
            match state.Document with
            | None -> ()
            | Some document ->
                let currentDocumentKey = state.Identity, state.DocumentRevision
                if synchronizedDocumentKey <> Some currentDocumentKey then
                    let query = RendererModel.queryDraft document.DefaultView
                    instrumentDraft <- query.Instrument
                    intervalDraft <- query.IntervalMinutes
                    fromDateDraft <- query.FromUtc
                    toDateDraft <- query.ToUtcExclusive
                    let currentSchemas = editorSchemasNow ()
                    if currentSchemas |> Array.exists (fun schema -> schema.TemplateKey = selectedTemplate.Value) |> not then
                        match currentSchemas |> Array.tryHead with
                        | Some schema -> resetEditorFor schema.TemplateKey
                        | None -> closeRowEditor ()
                    match pendingAddRowId with
                    | Some rowId when document.Rows |> Array.exists (fun row -> row.RowId = rowId) ->
                        pendingAddRowId <- None
                        setUiState { uiState.Value with AddRowOpen = false; Feedback = "Row added." }
                    | _ -> ()
                    completeEditorMutation state.Identity document state.DocumentRevision
                    synchronizedDocumentKey <- Some currentDocumentKey
            div [ attr.style "display:contents;" ] [
                header [ attr.style "display:flex; flex-direction:column; gap:7px; padding:10px 12px 8px; background:#fff; border-bottom:1px solid #dbe3ee;" ] [
                    div [ attr.style "display:flex; align-items:center; justify-content:space-between; gap:10px; flex-wrap:wrap;" ] [
                        div [ attr.style "min-width:0;" ] [
                            h2 [ Attr.Create "data-testid" "ta-workspace-title"; attr.style "margin:0; font-size:17px; line-height:22px; font-weight:700; color:#152944;" ] [ text (state.Document |> Option.map _.Title |> Option.defaultValue pending.Title) ]
                            div [ Attr.Create "data-testid" "ta-canvas-identity"; attr.style "font-size:11px; color:#667891; white-space:nowrap; overflow:hidden; text-overflow:ellipsis;" ] [
                                runtimeState.View
                                |> View.Map (fun current -> "canvas " + canvasIdText current.Identity.CanvasInstanceId + " / revision " + string current.DataRevision)
                                |> textView
                            ]
                        ]
                        View.Map2 (fun current zone -> current, zone) runtimeState.View displayTime.Zone
                        |> View.Map (fun (current, zone) ->
                            let status = RendererModel.statusPresentation (current.Document |> Option.map _.StatusRef |> Option.defaultValue "") current
                            div [ attr.style "display:flex; align-items:center; gap:5px; flex-wrap:wrap; justify-content:flex-end;" ] [
                                div [ Attr.Create "data-testid" "ta-freshness"; Attr.Create "data-freshness" (freshnessClass status.Freshness); attr.style "border:1px solid #9fb0c6; border-radius:4px; padding:3px 7px; font-size:11px; font-weight:650; color:#27415f; background:#f8fafc;" ] [ text status.Label ]
                                div [ Attr.Create "data-testid" "ta-poll-state"; Attr.Create "data-poll-state" (pollText current.Poll); attr.style "border:1px solid #c3cfdd; border-radius:4px; padding:3px 7px; font-size:10px; color:#53667d; background:#fff;" ] [ text (pollText current.Poll) ]
                            ] :> Doc)
                        |> Doc.EmbedView
                    ]
                    View.Map2 (fun current zone -> current, zone) runtimeState.View displayTime.Zone
                    |> View.Map (fun (current, zone) ->
                        let status = RendererModel.statusPresentation (current.Document |> Option.map _.StatusRef |> Option.defaultValue "") current
                        div [ Attr.Create "data-testid" "ta-status-detail"; Attr.Create "data-display-time-zone" (SduiDisplayTimeZone.id zone); attr.style "display:flex; gap:10px; flex-wrap:wrap; min-height:16px; font-size:10px; color:#60738b;" ] [
                            if current.Document.IsNone then
                                let bootstrap = RendererModel.workspaceBootstrapPresentation current
                                yield span [ Attr.Create "data-testid" "ta-workspace-bootstrap"; Attr.Create "data-state" bootstrap.State ] [ text bootstrap.Detail ]
                            match status.Watermark with
                            | Some value -> yield span [ Attr.Create "data-canonical-event-time" value ] [ text ("watermark " + TaDisplayTimeFormatter.fullOrOriginal zone value) ]
                            | None -> ()
                            match status.Quality with
                            | Some value -> yield span [] [ text ("quality " + value) ]
                            | None -> ()
                            match status.Error with
                            | Some value -> yield span [ Attr.Create "data-testid" "ta-last-good-error"; attr.style "color:#a33b43; font-weight:600;" ] [ text value ]
                            | None -> ()
                        ] :> Doc)
                    |> Doc.EmbedView
                    div [ Attr.Create "data-testid" "ta-query-toolbar"; attr.style "display:grid; grid-template-columns:repeat(auto-fit,minmax(120px,1fr)); gap:6px; align-items:end;" ] [
                        let owned=runtimeState.Value.Document |> Option.exists(fun document -> Map.tryFind "query.rangeOwnedBySource" document.DefaultView=Some(SduiValue.Bool true))
                        yield label [ attr.style "display:flex; flex-direction:column; gap:2px; min-width:0; font-size:10px; color:#60738b;" ] [
                            yield text "Instrument"
                            if owned then yield span [Attr.Create "data-testid" "ta-source-instrument";attr.style "padding:7px 0; color:#27415f;"] [text instrumentDraft]
                            else yield inputText "ta-instrument" "Instrument" instrumentDraft (fun value -> instrumentDraft <- value)
                        ]
                        yield label [ attr.title "K interval for the new indicator"; attr.style "display:flex; flex-direction:column; gap:2px; min-width:0; font-size:10px; color:#60738b;" ] [ text "Interval"; selectInput "ta-interval" intervalDraft [ "1", "1m"; "5", "5m"; "30", "30m"; "60", "60m"; "930", "Session"; "1380", "Daily" ] (fun value -> intervalDraft <- value) ]
                        if not owned then
                            yield label [ attr.style "display:flex; flex-direction:column; gap:2px; min-width:0; font-size:10px; color:#60738b;" ] [ text "From"; inputText "ta-from" "YYYY-MM-DD" fromDateDraft (fun value -> fromDateDraft <- value) ]
                            yield label [ attr.style "display:flex; flex-direction:column; gap:2px; min-width:0; font-size:10px; color:#60738b;" ] [ text "To"; inputText "ta-to" "YYYY-MM-DD" toDateDraft (fun value -> toDateDraft <- value) ]
                            yield primaryButtonView "ta-apply-query" "Load / Apply" commandsDisabledView commandsDisabledNow applyQuery
                    ]
                    div [ Attr.Create "data-testid" "ta-local-toolbar"; attr.style "display:flex; align-items:center; gap:5px; flex-wrap:wrap;" ]
                        ([ compactRemoteButton "ta-pan-left" "←" "Pan earlier" viewportCommandsDisabledView viewportCommandsDisabledNow (fun () ->
                               let visible = resolvedWindow uiState.Value
                               panWindow (-max 1 visible.Count))
                           compactRemoteButton "ta-pan-right" "→" "Pan later" viewportCommandsDisabledView viewportCommandsDisabledNow (fun () ->
                               let visible = resolvedWindow uiState.Value
                               panWindow (max 1 visible.Count))
                           compactRemoteButton "ta-zoom-in" "+" "Show fewer bars" viewportCommandsDisabledView viewportCommandsDisabledNow (fun () -> zoomWindow -8)
                           compactRemoteButton "ta-zoom-out" "−" "Show more bars" viewportCommandsDisabledView viewportCommandsDisabledNow (fun () -> zoomWindow 8)
                           compactRemoteButton "ta-reset-view" "Reset View" "Reset local viewport to the latest bars" viewportCommandsDisabledView viewportCommandsDisabledNow resetWindow
                           compactRemoteButton "ta-reset-canvas" "Reset Canvas" "Request server canvas reset" commandsDisabledView commandsDisabledNow (fun () ->
                               startAction
                                   (SduiAction.ResetCanvas(currentCanvasId ()))
                                   "Canvas reset accepted."
                                   (fun () ->
                                       setUiState
                                           { uiState.Value with
                                               HiddenRows = Set.empty
                                               HiddenTraces = Set.empty
                                               RemovedTraces = Set.empty })) ]
                         @ (if (editorSchemasNow ()).Length > 0 then
                                [ compactButton "ta-add-row-toggle" "Add Row" "Open row request editor" (fun () ->
                                      if uiState.Value.AddRowOpen then closeRowEditor ()
                                      else openNewRowEditor ()) ]
                            else
                                [])
                          @ [ span [ attr.style "margin-left:auto; color:#60738b; font-size:11px;" ] [ text "viewport changes request the selected event-time range when enabled" ] ])
                    uiState.View
                    |> View.Map (fun ui ->
                        div [ Attr.Create "data-testid" "ta-row-toggles"; attr.style "display:flex; flex-direction:column; align-items:stretch; gap:4px; width:100%; min-width:0;" ] [
                            for row in state.Document |> Option.map _.Rows |> Option.defaultValue [||] do
                                let hidden = not row.Visible || Set.contains row.RowId ui.HiddenRows
                                let displayLabel = rowDisplayLabelWithEditor (editorSchemasNow ()) row
                                let editable =
                                    match TaRowEditorBinding.tryResolve (editorSchemasNow ()) row with
                                    | Ok(Some _) -> true
                                    | _ -> false
                                let controllableTraces =
                                    RendererModel.effectiveTraces row
                                    |> Array.filter (fun trace ->
                                        trace.Visible
                                        && trace.Kind <> TaTraceKind.Marker
                                        && trace.Kind <> TaTraceKind.OverviewStripe
                                        && not (Set.contains (row.RowId, trace.TraceId) ui.RemovedTraces))
                                yield
                                    div [
                                        Attr.Create "data-testid" ("ta-row-control-line-" + row.RowId)
                                        Attr.Create "data-row-id" row.RowId
                                        attr.style "display:flex; align-items:center; gap:5px; width:100%; min-width:0; height:40px; max-height:40px; overflow:hidden; box-sizing:border-box;"
                                    ] [
                                        yield div [
                                            Attr.Create "data-testid" ("ta-row-controls-" + row.RowId)
                                            attr.style "display:inline-flex; align-items:stretch; flex:0 1 auto; min-width:0; max-width:100%; height:26px; white-space:nowrap;"
                                        ] [
                                            yield button [
                                                attr.``type`` "button"
                                                Attr.Create "data-testid" ("ta-toggle-row-" + row.RowId)
                                                Attr.Create "aria-pressed" (if hidden then "false" else "true")
                                                attr.title displayLabel
                                                attr.style (if hidden then "height:26px; min-width:0; max-width:360px; flex:1 1 auto; overflow:hidden; text-overflow:ellipsis; white-space:nowrap; border:1px solid #c8d2df; border-right:0; border-radius:4px 0 0 4px; background:#fff; color:#7a8798; padding:2px 7px; font-size:11px; cursor:pointer;" else "height:26px; min-width:0; max-width:360px; flex:1 1 auto; overflow:hidden; text-overflow:ellipsis; white-space:nowrap; border:1px solid #7da39d; border-right:0; border-radius:4px 0 0 4px; background:#edf8f6; color:#155d55; padding:2px 7px; font-size:11px; cursor:pointer;")
                                                if onRowVisibility.IsSome then
                                                    attr.disabledBool commandsDisabledView
                                                on.click (fun _ _ -> setRowVisibility row.RowId hidden)
                                            ] [ text displayLabel ]
                                            if editable then
                                                yield button [
                                                    attr.``type`` "button"
                                                    Attr.Create "data-testid" ("ta-edit-row-" + row.RowId)
                                                    attr.title ("Edit " + displayLabel + " parameters")
                                                    attr.disabledBool commandsDisabledView
                                                    Attr.Dynamic "style" (commandsDisabledView |> View.Map (fun disabled ->
                                                        if disabled then "width:52px; min-width:52px; height:26px; flex:0 0 52px; border:1px solid #c8d2df; border-right:0; background:#edf1f5; color:#8b98a8; padding:2px 7px; font-size:11px; font-weight:600; cursor:not-allowed;"
                                                        else "width:52px; min-width:52px; height:26px; flex:0 0 52px; border:1px solid #7f9fbe; border-right:0; background:#e8f2ff; color:#174f82; padding:2px 7px; font-size:11px; font-weight:600; cursor:pointer;"))
                                                    on.click (fun _ _ ->
                                                        if not (commandsDisabledNow ()) then openRowEditor row)
                                                ] [ text "Edit" ]
                                            if not (actionAllowed "remove-trace") then
                                                yield button [
                                                    attr.``type`` "button"
                                                    Attr.Create "data-testid" ("ta-remove-row-" + row.RowId)
                                                    attr.title ("Remove " + displayLabel + " row")
                                                    attr.disabledBool commandsDisabledView
                                                    Attr.Dynamic "style" (commandsDisabledView |> View.Map (fun disabled ->
                                                        if disabled then "width:26px; height:26px; border:1px solid #c8d2df; border-radius:0 4px 4px 0; background:#edf1f5; color:#8b98a8; padding:0; font-size:14px; cursor:not-allowed;"
                                                        else "width:26px; height:26px; border:1px solid #c8a7ab; border-radius:0 4px 4px 0; background:#fff; color:#8d3039; padding:0; font-size:14px; cursor:pointer;"))
                                                    on.click (fun _ _ ->
                                                        if not (commandsDisabledNow ()) then
                                                            startAction (SduiAction.RemoveTaRow(currentCanvasId (), row.RowId)) (displayLabel + " row removal accepted.") ignore)
                                                ] [ text "×" ]
                                        ]
                                        if controllableTraces.Length > 0 then
                                            yield div [
                                                Attr.Create "data-testid" ("ta-trace-toggles-" + row.RowId)
                                                attr.style "display:flex; align-items:center; flex:1 1 auto; min-width:0; height:38px; gap:3px; padding:0 0 2px 3px; border-left:1px solid #d7e0eb; box-sizing:border-box; overflow-x:auto; overflow-y:hidden; flex-wrap:nowrap; white-space:nowrap;"
                                            ] [
                                                for trace in controllableTraces do
                                                    let traceHidden = Set.contains (row.RowId, trace.TraceId) ui.HiddenTraces
                                                    let traceLabel = if String.IsNullOrWhiteSpace trace.Label then trace.TraceId else trace.Label
                                                    yield div [ attr.style "display:inline-flex; align-items:stretch; flex:0 0 auto; height:24px;" ] [
                                                        yield button [
                                                            attr.``type`` "button"
                                                            Attr.Create "data-testid" ("ta-toggle-trace-" + row.RowId + "-" + trace.TraceId)
                                                            Attr.Create "data-row-id" row.RowId
                                                            Attr.Create "data-trace-id" trace.TraceId
                                                            Attr.Create "aria-pressed" (if traceHidden then "false" else "true")
                                                            attr.title ((if traceHidden then "Show " else "Hide ") + traceLabel + " trace")
                                                            attr.style (if traceHidden then "height:24px; border:1px solid #c8d2df; border-radius:4px 0 0 4px; background:#fff; color:#7a8798; padding:2px 7px; font-size:10px; cursor:pointer;" else "height:24px; border:1px solid #9cb3cc; border-radius:4px 0 0 4px; background:#f4f8fc; color:#315d88; padding:2px 7px; font-size:10px; cursor:pointer;")
                                                            on.click (fun _ _ ->
                                                                let key = row.RowId, trace.TraceId
                                                                let nextHidden =
                                                                    if traceHidden then Set.remove key uiState.Value.HiddenTraces
                                                                    else Set.add key uiState.Value.HiddenTraces
                                                                setUiState { uiState.Value with HiddenTraces = nextHidden })
                                                        ] [ text traceLabel ]
                                                        if actionAllowed "remove-trace" then
                                                            yield button [
                                                                attr.``type`` "button"
                                                                Attr.Create "data-testid" ("ta-remove-trace-" + row.RowId + "-" + trace.TraceId)
                                                                attr.title ("Remove " + traceLabel + " trace until Reset Canvas")
                                                                attr.disabledBool commandsDisabledView
                                                                Attr.Dynamic "style" (commandsDisabledView |> View.Map (fun disabled ->
                                                                    if disabled then "width:24px; height:24px; border:1px solid #c8d2df; border-left:0; border-radius:0 4px 4px 0; background:#edf1f5; color:#8b98a8; padding:0; font-size:13px; cursor:not-allowed;"
                                                                    else "width:24px; height:24px; border:1px solid #c8a7ab; border-left:0; border-radius:0 4px 4px 0; background:#fff; color:#8d3039; padding:0; font-size:13px; cursor:pointer;"))
                                                                on.click (fun _ _ ->
                                                                    if not (commandsDisabledNow ()) then
                                                                        let key = row.RowId, trace.TraceId
                                                                        startAction
                                                                            (SduiAction.RemoveTaTrace(currentCanvasId (), row.RowId, trace.TraceId))
                                                                            (traceLabel + " trace removal accepted.")
                                                                            (fun () ->
                                                                                setUiState
                                                                                    { uiState.Value with
                                                                                        HiddenTraces = Set.remove key uiState.Value.HiddenTraces
                                                                                        RemovedTraces = Set.add key uiState.Value.RemovedTraces }))
                                                            ] [ text "×" ]
                                                    ]
                                            ]
                                    ]
                        ] :> Doc)
                    |> Doc.EmbedView
                    uiState.View
                    |> View.Map (fun ui ->
                        if not ui.AddRowOpen then Doc.Empty
                        else
                            div [ Attr.Create "data-testid" "ta-add-row-editor"; attr.style "display:flex; flex-direction:column; gap:7px; padding:7px; border:1px solid #cbd6e5; border-radius:5px; background:#f8fafc;" ] [
                                genericEditor ()
                                div [ attr.style "display:flex; align-items:center; justify-content:flex-end; gap:6px;" ] [
                                    match editingRowId with
                                    | Some rowId ->
                                        yield span [ Attr.Create "data-testid" "ta-row-editor-mode"; attr.style "margin-right:auto; font-size:11px; color:#40536d;" ] [ text ("Editing " + rowId) ]
                                    | None -> ()
                                    yield compactButton "ta-add-row-cancel" "Cancel" "Close without submitting" closeRowEditor
                                    yield primaryButtonView "ta-add-row-submit" (if editingRowId.IsSome then "Apply" else "Add") commandsDisabledView commandsDisabledNow addRow
                                ]
                            ] :> Doc)
                    |> Doc.EmbedView
                    uiState.View
                    |> View.Map (fun ui ->
                        if String.IsNullOrWhiteSpace ui.Feedback then Doc.Empty
                        else div [ Attr.Create "data-testid" "ta-feedback"; attr.style "font-size:11px; color:#40536d; min-height:15px;" ] [ text ui.Feedback ] :> Doc)
                    |> Doc.EmbedView
                ]
                match state.Document with
                | Some document -> viewportControls document
                | None -> emptyViewportControls ()
            ] :> Doc

        div [
            attr.``class`` "ptcs-ta-workspace"
            Attr.Create "data-testid" "ta-workspace"
            Attr.Dynamic "data-document-present" (runtimeState.View |> View.Map (fun state -> if state.Document.IsSome then "true" else "false"))
            Attr.Dynamic "data-display-time-zone" (displayTime.Zone |> View.Map SduiDisplayTimeZone.id)
            attr.style "display:flex; flex-direction:column; min-width:0; width:100%; min-height:640px; color:#142033; background:#f4f7fb; font-family:Segoe UI, Arial, sans-serif; letter-spacing:0;"
        ] [
            div [ Attr.Create "data-testid" "ta-workspace-chrome"; attr.style "min-width:0;" ] [
                runtimeState.View
                |> View.MapCachedBy sameDocumentShell renderChrome
                |> Doc.EmbedView
            ]
            div [
                Attr.Create "data-testid" "ta-global-overview-slot"
                Attr.Dynamic "data-global-read-only" (globalImageReadOnly.View |> View.Map (fun value -> if value then "true" else "false"))
                Attr.Dynamic "aria-disabled" (globalImageReadOnly.View |> View.Map (fun value -> if value then "true" else "false"))
                Attr.Dynamic "style" (globalImageReadOnly.View |> View.Map (fun readOnly ->
                    "min-width:0; padding:0 8px 8px; background:#f8fafc;" + (if readOnly then " pointer-events:none;" else "")))
            ] [ globalContent.View |> Doc.EmbedView ]
            runtimeState.View
            |> View.MapCachedBy sameDocumentShell (fun state ->
                match state.Document with
                | None -> Doc.Empty
                | Some document ->
                    let currentPlotPalette = plotPalette document.DefaultView
                    div [ attr.style "display:flex; flex-direction:column; min-width:0;" ] [
                        View.Map2 (fun ((state, preparedDataForShell): RuntimeState * TaPreparedRendererData) ui ->
                            let evaluationStarted = Date.Now()
                            chartRenderSequence <- chartRenderSequence + 1
                            let renderSequence = chartRenderSequence
                            chartWorkGeneration <- chartWorkGeneration + 1
                            dataWorkGeneration <- dataWorkGeneration + 1
                            let workGeneration = chartWorkGeneration
                            preparedRowsReady.Value <- false
                            let projectionCandidateGeneration = pendingProjectionFor state
                            chartStackElement <- null
                            cursorPanelElement <- null
                            let visibleRows =
                                if preparedDataReady then
                                    document.Rows
                                    |> Array.filter (fun row ->
                                        row.Visible
                                        && not (Set.contains row.RowId ui.HiddenRows)
                                        && (RendererModel.effectiveTraces row
                                            |> Array.exists (fun trace ->
                                                trace.Visible
                                                && trace.Kind <> TaTraceKind.Marker
                                                && trace.Kind <> TaTraceKind.OverviewStripe
                                                && not (Set.contains (row.RowId, trace.TraceId) ui.RemovedTraces))))
                                else
                                    [||]
                            let cursorReaderCount =
                                visibleRows
                                |> Array.sumBy (fun row ->
                                    RendererModel.effectiveTraces row
                                    |> Array.filter (fun trace ->
                                        let key = row.RowId, trace.TraceId
                                        trace.Visible && not (Set.contains key ui.HiddenTraces) && not (Set.contains key ui.RemovedTraces))
                                    |> Array.length)
                            let referenceTimeline = RendererModel.referenceTimelineForDocumentPrepared document preparedDataForShell
                            let referenceLength = referenceTimeline.Length
                            let maximumVisibleBars = maximumVisibleBarsFor document
                            let visibleWindow =
                                RendererModel.resolveWindow
                                    options.MinimumVisibleBars
                                    maximumVisibleBars
                                    referenceLength
                                    ui.FollowLatest
                                    ui.Window
                            let coverageProjection = readLoadedCoverage document.DefaultView preparedDataForShell.RawData
                            let navigatorWindow window =
                                RendererModel.tryCoverageNavigatorWindowResolved referenceLength window document.DefaultView preparedDataForShell.RawData
                                |> Option.map (fun (_, total, globalWindow) -> total, globalWindow)
                                |> Option.defaultValue (referenceLength, window)
                            let loadedObservationCount, globalVisibleWindow = navigatorWindow visibleWindow
                            let activeDetailStart =
                                coverageProjection
                                |> Option.map (fun value -> string value.ActiveDetail.StartObservationOrdinal)
                                |> Option.defaultValue ""
                            let activeDetailCount =
                                coverageProjection
                                |> Option.map (fun value -> string value.ActiveDetail.ObservationCount)
                                |> Option.defaultValue ""
                            let visibleTimestamps = RendererModel.selectWindow visibleWindow referenceTimeline
                            let rowDataStates = visibleRows |> Array.map (fun _ -> Var.Create preparedDataForShell)
                            let rowHeights =
                                visibleRows
                                |> Array.map (fun row ->
                                    let traces =
                                        RendererModel.effectiveTraces row
                                        |> Array.filter (fun trace ->
                                            let key = row.RowId, trace.TraceId
                                            trace.Visible && not (Set.contains key ui.HiddenTraces) && not (Set.contains key ui.RemovedTraces))
                                    rowHeightStateFor row traces)
                            let readyRowCount = Var.Create 0
                            let currentRowLegendElements: Element array = Array.create visibleRows.Length null
                            latestRowLegendElements <- currentRowLegendElements
                            let rowDocs =
                                visibleRows
                                |> Array.mapi (fun index row ->
                                    let reservedHeight = rowHeights[index].Value + 82
                                    Var.Create<Doc>(
                                        div [
                                            Attr.Create "data-testid" ("ta-row-loading-" + row.RowId)
                                            attr.style ($"height:{reservedHeight}px; min-height:{reservedHeight}px; padding:12px; border-top:1px solid #e1e7ef; box-sizing:border-box; color:#718197; background:#fff;")
                                        ] [ text ("Preparing " + rowDisplayLabel row + "...") ] :> Doc))
                            let stagedCursorReaders: ((int -> TaCursorValue option) array option) array = Array.create visibleRows.Length None
                            let stagedLegendReaders: ((int -> TaRowValuePresentation option) array option) array = Array.create visibleRows.Length None
                            let stagedLegendValueReaders: ((unit -> TaRowValuePresentation option) array option) array = Array.create visibleRows.Length None
                            let stagedMarkerCursorReaders: ((int -> TaMarkerCursorItem array) option) array = Array.create visibleRows.Length None
                            activeRowDataStates <- rowDataStates
                            latestCursorTimestamps <- visibleTimestamps
                            latestCursorReaders <- [||]
                            latestLegendReaders <- Map.empty
                            latestLegendValueReaders <- Map.empty
                            latestMarkerCursorReaders <- Map.empty

                            let synchronizeReaders () =
                                latestCursorReaders <- stagedCursorReaders |> Array.choose id |> Array.collect id
                                latestLegendReaders <-
                                    stagedLegendReaders
                                    |> Array.mapi (fun index readers -> readers |> Option.map (fun values -> visibleRows[index].RowId, values))
                                    |> Array.choose id
                                    |> Map.ofArray
                                latestLegendValueReaders <-
                                    stagedLegendValueReaders
                                    |> Array.mapi (fun index readers -> readers |> Option.map (fun values -> visibleRows[index].RowId, values))
                                    |> Array.choose id
                                    |> Map.ofArray
                                latestMarkerCursorReaders <-
                                    stagedMarkerCursorReaders
                                    |> Array.mapi (fun index reader -> reader |> Option.map (fun value -> visibleRows[index].RowId, value))
                                    |> Array.choose id
                                    |> Map.ofArray
                                applyCursorIndex (displayedCursorIndex |> Option.orElse cursorIndex.Value)

                            let rowBuildTimings = ResizeArray<string>()
                            let rowsStarted = Date.Now()
                            let prepareRows () =
                                if workGeneration = chartWorkGeneration then
                                    for index in 0 .. visibleRows.Length - 1 do
                                        let rowStarted = Date.Now()
                                        let prepared = rowDataStates[index].Value
                                        let rowDoc, cursorReaders, legendReaders, latestLegendReadersForRow, markerCursorReader =
                                            renderRowReactivePreparedLiveWithGuidesAndPreview
                                                mainPlotBoundaryPreview.View
                                                guideTool
                                                guides
                                                currentPlotPalette
                                                displayTime
                                                state
                                                ui
                                                prepared
                                                rowDataStates[index].View
                                                visibleTimestamps
                                                cursorIndex.View
                                                setCursorIndex
                                                commitCursorIndex
                                                true
                                                (document.BaseRowId = Some visibleRows[index].RowId)
                                                rowHeights[index]
                                                scheduleCursorGeometryRefresh
                                                (fun node ->
                                                    currentRowLegendElements[index] <- node
                                                    scheduleVisibleValueRefresh ())
                                                mainPlotInteractionMode.View
                                                (fun () -> mainPlotInteractionMode.Value)
                                                startMainPlotDrag
                                                toggleMainPlotMode
                                                consumeMainPlotClickSuppression
                                                (fun target hit candidates ->
                                                    document.BaseRowId
                                                    |> Option.iter (fun baseRowId -> publishPointActivation target state baseRowId hit candidates))
                                                visibleRows[index]
                                        if rowBuildTimings.Count < 16 then rowBuildTimings.Add(visibleRows[index].RowId + ":" + string (Date.Now() - rowStarted))
                                        stagedCursorReaders[index] <- Some cursorReaders
                                        stagedLegendReaders[index] <- Some legendReaders
                                        stagedLegendValueReaders[index] <- Some latestLegendReadersForRow
                                        stagedMarkerCursorReaders[index] <- Some markerCursorReader
                                        rowDocs[index].Value <- rowDoc
                                        readyRowCount.Value <- index + 1
                                    synchronizeReaders ()
                                    preparedRowsReady.Value <-
                                        RendererModel.arePreparedRowsReady visibleRows.Length readyRowCount.Value
                                    projectionCandidateGeneration
                                    |> Option.iter (fun generation -> completeProjection generation state)
                            prepareRows ()
                            let diagnosticRoot = JS.Document.DocumentElement
                            if not (isNull diagnosticRoot) then
                                diagnosticRoot.SetAttribute("data-renderer-chart-evaluation-sequence", string renderSequence)
                                diagnosticRoot.SetAttribute("data-renderer-chart-pre-row-ms", string (rowsStarted - evaluationStarted))
                                diagnosticRoot.SetAttribute("data-renderer-chart-row-build-ms", string (Date.Now() - rowsStarted))
                                diagnosticRoot.SetAttribute("data-renderer-chart-row-build-detail", rowBuildTimings |> Seq.truncate 16 |> String.concat "|")

                            let visibleStart = if globalVisibleWindow.Count = 0 then 0 else globalVisibleWindow.StartIndex + 1
                            let visibleEnd = globalVisibleWindow.StartIndex + globalVisibleWindow.Count
                            div [
                                Attr.Create "data-testid" "ta-chart-stack"
                                Attr.Create "data-chart-render-sequence" (string renderSequence)
                                Attr.Create "data-chart-preparation-generation" (string preparationGeneration)
                                Attr.Create "data-chart-render-reason" chartRenderReason
                                Attr.Dynamic "data-chart-document-revision" (runtimeState.View |> View.Map (fun current -> string current.DocumentRevision))
                                Attr.Dynamic "data-chart-data-revision" (runtimeState.View |> View.Map (fun current -> string current.DataRevision))
                                Attr.Dynamic "data-chart-transport-sequence" (runtimeState.View |> View.Map (fun current -> string current.LastTransportSequence))
                                Attr.Create "data-loaded-bars" (string loadedObservationCount)
                                Attr.Create "data-active-reference-bars" (string referenceLength)
                                Attr.Create "data-local-visible-start" (string visibleWindow.StartIndex)
                                Attr.Create "data-local-visible-count" (string visibleWindow.Count)
                                Attr.Create "data-active-detail-start" activeDetailStart
                                Attr.Create "data-active-detail-count" activeDetailCount
                                Attr.Create "data-visible-start" (string visibleStart)
                                Attr.Create "data-visible-end" (string visibleEnd)
                                Attr.Create "data-maximum-visible-bars" (string maximumVisibleBars)
                                Attr.Create "data-coverage-identity" (coverageProjection |> Option.map _.CoverageIdentity |> Option.defaultValue "")
                                Attr.Dynamic "data-coverage-revision" (runtimeState.View |> View.Map (fun current -> current.Document |> Option.bind (fun value -> readLoadedCoverage value.DefaultView current.Data) |> Option.map (fun value -> string value.CoverageRevision) |> Option.defaultValue ""))
                                Attr.Dynamic "data-query-generation" (runtimeState.View |> View.Map (fun current -> current.Document |> Option.bind (fun value -> readLoadedCoverage value.DefaultView current.Data) |> Option.map (fun value -> string value.QueryGeneration) |> Option.defaultValue ""))
                                Attr.Dynamic "data-preparation-pending" (preparationPending.View |> View.Map (fun pending -> if pending then "true" else "false"))
                                Attr.Create "data-follow-latest" (if ui.FollowLatest then "true" else "false")
                                Attr.Create "data-row-count" (string visibleRows.Length)
                                Attr.Create "data-visible-value-query-scope" "cursor-panel+row-legends"
                                Attr.Dynamic "data-ready-row-count" (readyRowCount.View |> View.Map string)
                                Attr.Create "data-cursor-index" ""
                                attr.style "position:relative; display:flex; flex-direction:column; min-width:0; padding:0 12px 14px;"
                                on.afterRender (fun node ->
                                    chartStackElement <- node
                                    publishViewportDispatchDiagnostics node
                                    publishQueryViewportSettlementDiagnostics node
                                    activeNavigatorDragMode
                                    |> Option.iter (fun drag -> node.SetAttribute("data-drag-mode", drag))
                                    latestCursorTimestamps <- visibleTimestamps
                                    applyCursorIndex cursorIndex.Value)
                            ] [
                                yield
                                    preparationPending.View
                                    |> View.Map (fun pending ->
                                        if pending then
                                            div [
                                                Attr.Create "data-testid" "ta-chart-preparation-pending"
                                                attr.style "position:absolute; top:8px; right:20px; z-index:20; pointer-events:none;"
                                            ] [
                                                span [ attr.style "padding:3px 7px; border:1px solid #cbd6e5; border-radius:4px; background:#f8fafc; color:#40536d; font-size:11px;" ] [ text "Preparing coverage…" ]
                                            ] :> Doc
                                        else
                                            Doc.Empty)
                                    |> Doc.EmbedView
                                yield div [
                                    Attr.Create "data-testid" "ta-cursor-panel"
                                    Attr.Dynamic "style" (initialGlobalPhase.View |> View.Map (fun phase ->
                                        if phase then "display:none;"
                                        else "order:1; display:flex; flex-direction:column; align-items:stretch; border-top:1px solid #dce4ef; background:#f8fafc;"))
                                    on.afterRender (fun node ->
                                        cursorPanelElement <- node
                                        scheduleVisibleValueRefresh ())
                                ] [
                                    yield button [
                                        attr.``type`` "button"
                                        Attr.Create "data-testid" "ta-cross-scale-values-toggle"
                                        Attr.Dynamic "aria-expanded" (crossScaleSummaryOpen.View |> View.Map (fun expanded -> if expanded then "true" else "false"))
                                        attr.style "height:28px; min-height:28px; padding:0 8px; border:0; background:#f8fafc; color:#40536d; font-size:11px; font-weight:650; text-align:left; cursor:pointer;"
                                        on.click (fun _ _ -> crossScaleSummaryOpen.Value <- not crossScaleSummaryOpen.Value)
                                    ] [ textView (crossScaleSummaryOpen.View |> View.Map (fun expanded -> if expanded then "Hide cross-scale values" else "Show cross-scale values")) ]
                                    yield div [
                                        Attr.Create "data-testid" "ta-cross-scale-values"
                                        Attr.Dynamic "data-expanded" (crossScaleSummaryOpen.View |> View.Map (fun expanded -> if expanded then "true" else "false"))
                                        Attr.Dynamic "style" (crossScaleSummaryOpen.View |> View.Map (fun expanded ->
                                            if expanded then "display:flex; align-items:center; gap:4px 12px; height:30px; min-height:30px; padding:0 8px; overflow-x:auto; overflow-y:hidden; white-space:nowrap; font-family:Consolas,monospace; font-size:11px; line-height:16px; color:#263b55;"
                                            else "display:none; height:30px; min-height:30px;"))
                                    ] [
                                        yield span [ Attr.Create "data-ta-cursor-hint" "true"; attr.style "flex:0 0 auto; font-size:11px; color:#718197;" ] [ text "Move the pointer over any chart row to inspect one shared bar." ]
                                        yield strong [ Attr.Create "data-ta-cursor-time" "true"; Attr.Create "hidden" "hidden"; attr.style "flex:0 0 auto; white-space:nowrap;" ] [ text "" ]
                                        for index in 0 .. cursorReaderCount - 1 do
                                            yield span [ Attr.Create "data-ta-cursor-value-index" (string index); Attr.Create "hidden" "hidden"; attr.style "flex:0 0 auto; white-space:nowrap;" ] [ text "" ]
                                    ]
                                ]
                                yield
                                    initialGlobalPhase.View
                                    |> View.Map (fun phase ->
                                        if phase then
                                            Doc.Empty
                                        elif visibleRows.Length = 0 then
                                            div [ attr.style "padding:18px; color:#667891;" ] [ text "No visible TA rows." ] :> Doc
                                        else
                                            div [ attr.style "display:contents;" ] [
                                                for rowDoc in rowDocs do
                                                    yield rowDoc.View |> Doc.EmbedView
                                            ] :> Doc)
                                    |> Doc.EmbedView
                                yield div [
                                    Attr.Create "data-testid" "ta-viewport-navigator"
                                    attr.style "order:-1; min-width:0; padding:0 8px 8px; border-bottom:1px solid #d4deea; background:#f8fafc;"
                                ] [
                                    div [ attr.style "min-width:0;" ] [
                                        shellPreparedFrame.View
                                        |> View.Map (fun (renderedState, currentPreparedData) ->
                                            let currentDocument = navigatorDocumentForRenderedFrame document renderedState
                                            let currentReferenceTimeline =
                                                RendererModel.referenceTimelineForDocumentPrepared currentDocument currentPreparedData
                                            let currentReferenceLength = currentReferenceTimeline.Length
                                            let currentCoverageProjection =
                                                readLoadedCoverage currentDocument.DefaultView currentPreparedData.RawData
                                            navigatorGestureFramePublicationSequence <- navigatorGestureFramePublicationSequence + 1
                                            publishNavigatorGestureTelemetry
                                                "publish"
                                                navigatorGestureFramePublicationSequence
                                                renderedState
                                                currentDocument
                                                currentPreparedData
                                                currentCoverageProjection
                                            navigatorGestureFrame.Value <-
                                                Some(renderedState, currentDocument, currentPreparedData, currentCoverageProjection)
                                            let overviewReferenceTimeline =
                                                currentCoverageProjection
                                                |> Option.bind RendererModel.tryOverviewTimeline
                                                |> Option.filter (Array.isEmpty >> not)
                                                |> Option.defaultValue currentReferenceTimeline
                                            let overviewDisplayTimeline =
                                                currentCoverageProjection
                                                |> Option.bind (fun projection ->
                                                    RendererModel.tryOverviewTimeline projection
                                                    |> Option.filter (Array.isEmpty >> not)
                                                    |> Option.map (fun _ -> projection.OverviewAnchors |> Array.map _.EventTimeUtc))
                                                |> Option.defaultValue currentReferenceTimeline
                                            let overviewPoints =
                                                let projected =
                                                    currentCoverageProjection
                                                    |> Option.map RendererModel.overviewPointsForCoverage
                                                    |> Option.defaultValue [||]
                                                if projected.Length > 0 then projected
                                                else
                                                    visibleRows
                                                    |> Array.collect RendererModel.effectiveTraces
                                                    |> Array.tryFind (fun trace -> trace.Visible && trace.Kind = TaTraceKind.Candlestick)
                                                    |> Option.map (fun trace ->
                                                        RendererModel.candleSeriesForTracePrepared trace currentPreparedData
                                                        |> RendererModel.overviewPointsFromCandles)
                                                    |> Option.defaultValue [||]
                                            let overviewStripeVisuals =
                                                visibleRows
                                                |> Array.collect RendererModel.effectiveTraces
                                                |> Array.filter (fun trace -> trace.Visible && trace.Kind = TaTraceKind.OverviewStripe)
                                                |> Array.collect (fun trace ->
                                                    RendererModel.overviewStripePlacementsPrepared
                                                        trace
                                                        currentPreparedData
                                                        overviewReferenceTimeline)
                                                |> RendererModel.overviewStripeVisuals
                                            let selectionWindowInputs =
                                                View.Map3
                                                    (fun draft currentUi activeGestureOverride ->
                                                        draft, currentUi, activeGestureOverride)
                                                    draftWindow.View
                                                    uiState.View
                                                    navigatorSelectionRatiosOverride.View
                                            let selectionWindow =
                                                View.Map2
                                                    (fun (draft, currentUi, activeGestureOverride) retainedAuthority ->
                                                        let currentVisibleWindow =
                                                            RendererModel.resolveWindow
                                                                options.MinimumVisibleBars
                                                                (maximumVisibleBarsFor currentDocument)
                                                                currentReferenceLength
                                                                currentUi.FollowLatest
                                                                currentUi.Window
                                                        RendererModel.navigatorSelectionRatiosForRenderWithAuthority
                                                            activeGestureOverride
                                                            currentCoverageProjection
                                                            currentReferenceTimeline
                                                            currentVisibleWindow
                                                            draft
                                                            retainedAuthority)
                                                    selectionWindowInputs
                                                    residentNavigatorAuthority.View
                                            let residentOverview =
                                                div [ Attr.Create "data-testid" "ta-overview-with-axis"; Attr.Create "data-resident-document-revision" (string renderedState.DocumentRevision); Attr.Create "data-resident-data-revision" (string renderedState.DataRevision); attr.style "min-width:0;" ] [
                                                    overviewSvgWithPaletteAndEventTime
                                                        currentPlotPalette
                                                        (displayTime.Zone |> View.Map TaDisplayTimeFormatter.fullOrOriginal)
                                                        overviewPoints
                                                        overviewStripeVisuals
                                                        overviewReferenceTimeline.Length
                                                        selectionWindow
                                                        (fun element ->
                                                            recordResidentMount renderedState element
                                                            activeNavigatorDragMode
                                                            |> Option.iter (fun drag -> element.SetAttribute("data-drag-mode", drag))
                                                            match activeNavigatorCursor with
                                                            | Some cursor ->
                                                                (element |> As<HTMLElement>).Style.SetProperty("cursor", cursor)
                                                            | None ->
                                                                match navigatorCursorAfterRender with
                                                                | Some cursor ->
                                                                    navigatorCursorAfterRender <- None
                                                                    (element |> As<HTMLElement>).Style.SetProperty("cursor", cursor)
                                                                | None -> ())
                                                        (fun navigatorRoot rawEvent ->
                                                            match navigatorGestureFrame.Value with
                                                            | Some(dragState, dragDocument, dragPreparedData, dragCoverageProjection) ->
                                                                publishNavigatorGestureTelemetry
                                                                    "pointerdown"
                                                                    navigatorGestureFramePublicationSequence
                                                                    dragState
                                                                    dragDocument
                                                                    dragPreparedData
                                                                    dragCoverageProjection
                                                                startNavigatorDrag
                                                                    dragState
                                                                    dragDocument
                                                                    dragPreparedData
                                                                    dragCoverageProjection
                                                                    navigatorRoot
                                                                    rawEvent
                                                            | None -> ())
                                                        finishNavigatorDragFromElement
                                                    // Keep the axis next to its SVG: the boundary labels may wrap.
                                                    residentTimeAxisForCoverageWithPalette
                                                        currentPlotPalette displayTime currentDocument currentPreparedData currentCoverageProjection
                                                    selectionBoundaryTimeLabels currentPlotPalette displayTime selectionWindow
                                                        (View.Map2 (fun frozen current -> frozen |> Option.orElse current)
                                                            navigatorBoundaryTimesOverride.View
                                                            (selectionWindow |> View.Map (RendererModel.selectionBoundaryTimes overviewDisplayTimeline)))
                                                    boundaryTimeLabelsWithApproximation currentPlotPalette displayTime "ta-resident-boundary-times" ""
                                                        ("載入首根 ","載入末根 ")
                                                        (View.Const(RendererModel.visibleBoundaryTimes overviewDisplayTimeline {StartIndex=0;Count=overviewDisplayTimeline.Length}
                                                            |> Option.map(fun (first,last) -> first,last,false)))
                                                ]
                                            let residentOverview =
                                                div [
                                                    Attr.Create "data-testid" "ta-resident-overview-slot"
                                                    Attr.Create "data-overview-sticky" "false"
                                                    attr.style "min-width:0;"
                                                    on.afterRender (fun node ->
                                                        attachResidentOverviewSticky currentPlotPalette.Surface (fun () -> chartStackElement) node)
                                                ] [ residentOverview ]
                                            match currentCoverageProjection |> Option.bind _.GlobalOverview with
                                            | None ->
                                                if ProjectionCommitGate.sameProjectionState runtimeState.Value renderedState then
                                                    if bootstrapMayShow || hasAuthoritativeGlobal then
                                                        retainOrResetGlobalContent renderedState
                                                    else
                                                        globalContent.Value <-
                                                            initialGlobalPhase.View
                                                            |> View.Map (fun initial -> if initial then loadingGlobalContent () else Doc.Empty)
                                                            |> Doc.EmbedView
                                                initialGlobalPhase.View
                                                |> View.Map (fun initial -> if initial then Doc.Empty else residentOverview :> Doc)
                                                |> Doc.EmbedView
                                            | Some globalOverview ->
                                                let authoritativeResident: TaResidentCoverageWindow =
                                                    { StartObservationOrdinal = globalOverview.ResidentStartObservationOrdinal
                                                      ObservationCount = globalOverview.ResidentObservationCount }
                                                let globalSelectionWindow =
                                                    globalResidentDraft.View
                                                    |> View.Map (fun draft ->
                                                        draft
                                                        |> Option.defaultValue authoritativeResident
                                                        |> RendererModel.globalResidentSelectionRatios globalOverview)
                                                let globalPoints = RendererModel.overviewPointsForAnchors globalOverview.Anchors
                                                let globalTimeline = globalOverview.Anchors |> Array.map _.EventTimeUtc
                                                let globalBoundaryTimes =
                                                    View.Map2 (fun draft ready ->
                                                        match draft with
                                                        | Some target ->
                                                            RendererModel.globalResidentBoundaryTimes globalOverview.Anchors target
                                                            |> Option.map (fun (first,last) -> first,last,true)
                                                        | None when ready ->
                                                            RendererModel.visibleBoundaryTimes currentReferenceTimeline {StartIndex=0;Count=currentReferenceTimeline.Length}
                                                            |> Option.map (fun (first,last) -> first,last,false)
                                                        | None -> None) globalResidentDraft.View preparedRowsReady.View
                                                let globalRangeText =
                                                    displayTime.Zone
                                                    |> View.Map (fun zone ->
                                                        if globalTimeline.Length = 0 then
                                                            "range unavailable"
                                                        else
                                                            TaDisplayTimeFormatter.fullOrOriginal zone globalTimeline[0]
                                                            + " – "
                                                            + TaDisplayTimeFormatter.fullOrOriginal zone globalTimeline[globalTimeline.Length - 1])
                                                let currentVisibleWindow =
                                                    RendererModel.resolveWindow options.MinimumVisibleBars
                                                        (maximumVisibleBarsFor currentDocument) currentReferenceLength
                                                        ui.FollowLatest ui.Window
                                                let residentDomain =
                                                    currentCoverageProjection
                                                    |> Option.map (RendererModel.resolveNavigatorGestureDomain
                                                        options.MinimumVisibleBars (maximumVisibleBarsFor currentDocument)
                                                        currentReferenceLength currentVisibleWindow residentNavigatorAuthority.Value)
                                                let residentObservationCount =
                                                    residentDomain |> Option.map _.DomainCount |> Option.defaultValue currentReferenceLength
                                                let visibleObservationCount =
                                                    residentDomain |> Option.map (fun domain -> domain.CommittedWindow.Count)
                                                    |> Option.defaultValue currentVisibleWindow.Count
                                                if ProjectionCommitGate.sameProjectionState runtimeState.Value renderedState then
                                                    bootstrapMayShow <- false
                                                    hasAuthoritativeGlobal <- true
                                                    publishedGlobalKey <- Some(ProjectionCommitGate.key renderedState)
                                                    publishedGlobalSource <- ProjectionCommitGate.globalDataSourceFingerprint renderedState
                                                    globalContent.Value <-
                                                        div [
                                                            Attr.Create "data-testid" "ta-global-overview-with-axis"
                                                            Attr.Create "data-global-document-revision" (string renderedState.DocumentRevision)
                                                            Attr.Create "data-global-data-revision" (string renderedState.DataRevision)
                                                            Attr.Create "data-global-coverage-identity" (currentCoverageProjection |> Option.map _.CoverageIdentity |> Option.defaultValue "")
                                                            Attr.Create "data-global-query-generation" (currentCoverageProjection |> Option.map (fun projection -> string projection.QueryGeneration) |> Option.defaultValue "")
                                                            Attr.Create "data-total-observation-count" (string globalOverview.TotalObservationCount)
                                                            Attr.Create "data-resident-start-observation-ordinal" (string globalOverview.ResidentStartObservationOrdinal)
                                                            Attr.Create "data-resident-observation-count" (string globalOverview.ResidentObservationCount)
                                                            attr.style "min-width:0;"
                                                        ] [
                                                            div [
                                                                Attr.Create "data-testid" "ta-global-overview-label"
                                                                Attr.Create "data-total-observation-count" (string globalOverview.TotalObservationCount)
                                                                Attr.Create "data-resident-observation-count" (string globalOverview.ResidentObservationCount)
                                                                attr.style "display:flex; align-items:center; gap:8px; min-width:0; height:18px; color:#40536d; font-family:Consolas,monospace; font-size:10px; line-height:18px; white-space:nowrap;"
                                                            ] [
                                                                strong [] [ text "GLOBAL" ]
                                                                span [] [
                                                                    textView (
                                                                        globalRangeText
                                                                        |> View.Map (fun rangeText ->
                                                                            rangeText
                                                                            + " / "
                                                                            + string globalOverview.TotalObservationCount
                                                                            + " total / "
                                                                            + string globalOverview.ResidentObservationCount
                                                                            + " resident"))
                                                                ]
                                                            ]
                                                            globalOverviewSvgWithPalette
                                                                currentPlotPalette
                                                                globalPoints
                                                                globalSelectionWindow
                                                                (fun element ->
                                                                    // Runtime receipt is not a rendered-frame handoff. Keep the
                                                                    // optimistic GLOBAL position until this replacement navigator
                                                                    // is actually mounted; the outgoing shell still owns old geometry.
                                                                    if element.IsConnected && ProjectionCommitGate.sameProjectionState runtimeState.Value renderedState then
                                                                        globalImageReadOnly.Value <- false
                                                                        recordGlobalMount renderedState element
                                                                        settleGlobalResidentProjection renderedState
                                                                    activeGlobalResidentCursor
                                                                    |> Option.iter (fun cursor ->
                                                                        element.SetAttribute("data-drag-outcome", "tracking")
                                                                        (element |> As<HTMLElement>).Style.SetProperty("cursor", cursor)))
                                                                startGlobalResidentDrag
                                                                finishGlobalResidentDragFromElement
                                                            boundaryTimeLabelsWithApproximation currentPlotPalette displayTime "ta-global-boundary-times" ""
                                                                ("載入首根 ","載入末根 ") globalBoundaryTimes
                                                            globalCalendarAxisWithPalette
                                                                currentPlotPalette
                                                                "ta-global-overview-time-axis"
                                                                "global-overview"
                                                                globalOverview.Anchors
                                                        ] :> Doc
                                                initialGlobalPhase.View
                                                |> View.Map (fun isInitialGlobalPhase ->
                                                    if isInitialGlobalPhase then
                                                        Doc.Empty
                                                    else
                                                        div [ Attr.Create "data-testid" "ta-resident-overview-shell"; attr.style "min-width:0;" ] [
                                                            div [
                                                                Attr.Create "data-testid" "ta-resident-overview-label"
                                                                Attr.Create "data-resident-observation-count" (string residentObservationCount)
                                                                Attr.Create "data-visible-observation-count" (string visibleObservationCount)
                                                                attr.style "display:flex; align-items:center; gap:8px; min-width:0; height:18px; color:#40536d; font-family:Consolas,monospace; font-size:10px; line-height:18px; white-space:nowrap;"
                                                            ] [
                                                                strong [] [ text "RESIDENT" ]
                                                                span [] [ text (string residentObservationCount + " loaded / " + string visibleObservationCount + " visible") ]
                                                            ]
                                                            residentOverview
                                                        ] :> Doc)
                                                |> Doc.EmbedView)
                                        |> Doc.EmbedView
                                    ]
                                ]
                            ] :> Doc) chartCommittedFrameView chartUiState.View
                        |> Doc.EmbedView
                    ] :> Doc)
            |> Doc.EmbedView
        ]

    let renderWithProjectionCommitAndDisplayTimeZoneAndBootstrapContent
        options callbacks onProjectionCommitted displayTimeZone bootstrapContent runtimeState =
        renderWithViewportIntentAndBootstrapContent
            options callbacks onProjectionCommitted displayTimeZone bootstrapContent ignore ignore None runtimeState

    let renderWithProjectionCommitAndDisplayTimeZone
        (options: TaRendererOptions)
        (callbacks: TaRendererCallbacks)
        (onProjectionCommitted: RuntimeState -> unit)
        (displayTimeZone: View<SduiDisplayTimeZone>)
        (runtimeState: Var<RuntimeState>) =
        renderWithProjectionCommitAndDisplayTimeZoneAndBootstrapContent
            options callbacks onProjectionCommitted displayTimeZone None runtimeState

    let renderWithHostViewportIntent
        (options: TaRendererOptions)
        (callbacks: TaRendererCallbacks)
        (onProjectionCommitted: RuntimeState -> unit)
        (displayTimeZone: View<SduiDisplayTimeZone>)
        (loader: unit -> Async<TaGlobalCoverageOverview option>)
        (registerHostViewportIntent: (unit -> unit) -> unit)
        (onLocalViewportIntent: unit -> unit)
        (runtimeState: Var<RuntimeState>) =
        let bootstrapContent =
            if RendererModel.authoritativeGlobalOverviewReady true runtimeState.Value then None
            else Some(renderGlobalOverviewBootstrapWithDisplayTimeZone displayTimeZone loader)
        renderWithViewportIntentAndBootstrapContent
            options callbacks onProjectionCommitted displayTimeZone bootstrapContent registerHostViewportIntent onLocalViewportIntent None runtimeState

    let renderWithHostViewportIntentAndRowVisibility
        options callbacks onProjectionCommitted displayTimeZone loader registerHostViewportIntent onLocalViewportIntent onRowVisibility (runtimeState: Var<RuntimeState>) =
        let bootstrapContent =
            if RendererModel.authoritativeGlobalOverviewReady true runtimeState.Value then None
            else Some(renderGlobalOverviewBootstrapWithDisplayTimeZone displayTimeZone loader)
        renderWithViewportIntentAndBootstrapContent
            options callbacks onProjectionCommitted displayTimeZone bootstrapContent registerHostViewportIntent onLocalViewportIntent (Some onRowVisibility) runtimeState

    let renderWithProjectionCommitAndDisplayTimeZoneAndGlobalOverviewBootstrap
        options callbacks onProjectionCommitted displayTimeZone loader runtimeState =
        renderWithHostViewportIntent
            options callbacks onProjectionCommitted displayTimeZone loader ignore ignore runtimeState

    let renderWithProjectionCommit
        (options: TaRendererOptions)
        (callbacks: TaRendererCallbacks)
        (onProjectionCommitted: RuntimeState -> unit)
        (runtimeState: Var<RuntimeState>) =
        let zone = Var.Create SduiDisplayTimeZone.Utc
        renderWithProjectionCommitAndDisplayTimeZone options callbacks onProjectionCommitted zone.View runtimeState

    let renderWithDisplayTimeZone
        (options: TaRendererOptions)
        (callbacks: TaRendererCallbacks)
        (displayTimeZone: View<SduiDisplayTimeZone>)
        (runtimeState: Var<RuntimeState>) =
        renderWithProjectionCommitAndDisplayTimeZone options callbacks ignore displayTimeZone runtimeState

    let render (options: TaRendererOptions) (callbacks: TaRendererCallbacks) (runtimeState: Var<RuntimeState>) =
        renderWithProjectionCommit options callbacks ignore runtimeState

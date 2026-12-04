namespace PulseTrade.Comm.Spa.Dynamic.Renderer

open System
open System.Collections.Generic
open PulseTrade.Comm.Spa.Dynamic.Contracts
open WebSharper

type TaTemporalPointPresentation =
    { SourceIntervalId: string
      ScaleKey: string
      IntervalStartUtc: string
      IntervalEndUtc: string
      EventTimeUtc: string option
      ObservedThroughUtc: string
      AvailableAtUtc: string option
      Finality: string
      Projection: string
      Quality: string option }

type TaCandlePoint =
    { Timestamp: string
      Open: float
      High: float
      Low: float
      Close: float
      Volume: float
      Temporal: TaTemporalPointPresentation option }

type TaOverviewCandlePoint =
    { Timestamp: string
      Open: float
      High: float option
      Low: float option
      Close: float
      Volume: float
      SourceStartIndex: int
      SourceEndExclusive: int }

type TaLinePoint =
    { Timestamp: string
      Value: float
      Temporal: TaTemporalPointPresentation option }

type TaMarkerPlacement =
    { TraceId: string
      TargetTraceId: string
      Position: float
      SlotIndex: int
      Lane: int
      Target: TaCandlePoint
      Marker: TaMarker }

type TaMarkerCursorItem =
    { MarkerId: string
      EventTimeUtc: string
      Category: string
      SourceKind: string
      Label: string
      Color: string
      Tooltip: string }

type TaMarkerOverflowCluster =
    { ClusterId: string
      TargetTraceId: string
      Position: float
      SlotIndex: int
      Anchor: TaMarkerAnchor
      Lane: int
      Markers: TaMarkerPlacement array }

type TaOverviewStripePlacement =
    { TraceId: string
      TargetTraceId: string
      CollisionGroup: string
      LayerOrder: int
      Position: float
      SlotIndex: int
      Stripe: TaOverviewStripe }

type TaOverviewStripeVisual =
    { TraceId: string
      TargetTraceId: string
      CollisionGroup: string
      LayerOrder: int
      Lane: int
      SlotIndex: int
      Stripes: TaOverviewStripe array }

type TaRowValuePresentation =
    { Timestamp: string
      Value: string }

type TaResolvedSeriesPoint =
    { Payload: SduiValue option
      Temporal: TaTemporalPointPresentation option }

type TaPreparedTemporalAxis =
    { Revision: float
      RawPoints: SduiValue array
      Points: Map<float, TaTemporalPointPresentation> }

type TaPreparedRendererData =
    { RawData: Map<string, SduiValue>
      ResolvedAxes: Map<string, TaPreparedTemporalAxis>
      ResolvedSeries: Map<string, TaResolvedSeriesPoint array> }

type TaPointHitCandidate =
    { RowId: string
      TraceId: string
      DataRef: string
      EventTimeUtc: string
      TraceKind: string
      Component: string
      ScaleKey: string
      Value: SduiValue
      X: float
      MinimumY: float
      MaximumY: float }

type TaPointActivationReceiptV1 =
    { Schema: string
      Identity: RuntimeIdentity
      CanvasInstanceId: CanvasInstanceId
      DocumentRevision: int64
      DataRevision: int64
      LastTransportSequence: int64
      CoverageIdentity: string option
      CoverageRevision: int64 option
      QueryGeneration: int64 option
      BaseRowId: string
      RowId: string
      TraceId: string
      DataRef: string
      EventTimeUtc: string
      TraceKind: string
      Component: string }

type TaPointActivationSeriesValueV2 =
    { TraceId: string
      DataRef: string
      TraceKind: string
      Component: string
      ScaleKey: string
      Value: SduiValue }

type TaPointActivationReceiptV2 =
    { Schema: string
      Identity: RuntimeIdentity
      CanvasInstanceId: CanvasInstanceId
      DocumentRevision: int64
      DataRevision: int64
      LastTransportSequence: int64
      CoverageIdentity: string option
      CoverageRevision: int64 option
      QueryGeneration: int64 option
      BaseRowId: string
      RowId: string
      TraceId: string
      DataRef: string
      EventTimeUtc: string
      TraceKind: string
      Component: string
      ScaleKey: string
      Value: SduiValue
      SameTimestampSeries: TaPointActivationSeriesValueV2 array }

type TaWorkSchedulingMetrics =
    { WorkCount: int
      TurnCount: int
      WorkMilliseconds: float
      QueueMilliseconds: float
      WallMilliseconds: float
      MaximumTurnMilliseconds: float
      PendingCount: int }

type TaVisibleWindow =
    { StartIndex: int
      Count: int }

[<RequireQualifiedAccess>]
type TaCoverageIntentProjectionSettlement =
    | Await
    | Reanchor of TaVisibleWindow
    | Reject

type TaResidentCoverageWindow =
    { StartObservationOrdinal: int64
      ObservationCount: int }

type TaResidentNavigatorAuthority =
    { CoverageIdentity: string
      ResidentStartObservationOrdinal: int64
      ResidentObservationCount: int
      NavigationDomainCount: int
      ActiveDetailStartIndex: int }

[<RequireQualifiedAccess>]
type TaMainPlotInteractionMode =
    | Cursor
    | Resize

[<RequireQualifiedAccess>]
type TaChartGuideTool =
    | Vertical
    | Horizontal
    | Cross

type TaChartGuide =
    { Tool: TaChartGuideTool
      RowId: string
      Timestamp: string
      Value: float }

type TaNavigatorGestureDomain =
    { DomainCount: int
      CommittedWindow: TaVisibleWindow
      UsesResidentAuthority: bool }

type TaGlobalCalendarTick =
    { AnchorIndex: int
      EventTimeUtc: string
      Label: string
      IsYearBoundary: bool
      Lane: int }

type TaProjectionCommitKey =
    { Identity: RuntimeIdentity
      DocumentRevision: int64
      DataRevision: int64
      LastTransportSequence: int64
      CoverageIdentity: string option
      CoverageRevision: int64 option
      QueryGeneration: int64 option }

type TaProjectionCommitCandidate =
    { Generation: int
      State: RuntimeState }

type TaProjectionCommitGateState =
    { Generation: int
      Pending: TaProjectionCommitCandidate option
      LastCommitted: TaProjectionCommitKey option }

[<JavaScript; RequireQualifiedAccess>]
module ProjectionCommitGate =
    let coverageKey (state: RuntimeState) =
        state.Document
        |> Option.bind (fun document ->
            match TaLoadedCoverageCodec.tryDecode document.DefaultView with
            | Ok(Some projection) ->
                Some(
                    Some projection.CoverageIdentity,
                    Some projection.CoverageRevision,
                    Some projection.QueryGeneration)
            | _ -> None)
        |> Option.defaultValue (None, None, None)

    let key (state: RuntimeState) =
        let coverageIdentity, coverageRevision, queryGeneration = coverageKey state
        { Identity = state.Identity
          DocumentRevision = state.DocumentRevision
          DataRevision = state.DataRevision
          LastTransportSequence = state.LastTransportSequence
          CoverageIdentity = coverageIdentity
          CoverageRevision = coverageRevision
          QueryGeneration = queryGeneration }

    let sameProjectionKey left right =
        left.Identity = right.Identity
        && left.DocumentRevision = right.DocumentRevision
        && left.DataRevision = right.DataRevision
        && left.CoverageIdentity = right.CoverageIdentity
        && left.CoverageRevision = right.CoverageRevision
        && left.QueryGeneration = right.QueryGeneration

    let sameProjectionState left right =
        sameProjectionKey (key left) (key right)

    let canRetainGlobalContent (current: TaProjectionCommitKey) hasResolvedGlobal published =
        hasResolvedGlobal
        && (published
            |> Option.exists (fun previous ->
                previous.Identity = current.Identity
                && previous.CoverageIdentity = current.CoverageIdentity))

    let globalDataSourceFingerprint (state: RuntimeState) =
        state.Document
        |> Option.bind (fun document -> Map.tryFind "query.dataSourceFingerprint" document.DefaultView)
        |> Option.bind (function
            | SduiValue.Text value when not (String.IsNullOrWhiteSpace value) -> Some value
            | _ -> None)

    let canRetainGlobalImage current hasResolvedGlobal currentSource publishedSource (published: TaProjectionCommitKey option) =
        let validSource = Option.filter (String.IsNullOrWhiteSpace >> not)
        let sameSource, differentSource =
            match validSource currentSource, validSource publishedSource with
            | Some current, Some previous -> current = previous, current <> previous
            | _ -> false, false
        published.IsSome
        && not differentSource
        && (sameSource || canRetainGlobalContent current hasResolvedGlobal published)

    let mountedOverviewsReady requiresGlobal (candidate: TaProjectionCommitKey) globalMounted residentMounted =
        let matches mounted = mounted |> Option.exists (sameProjectionKey candidate)
        matches residentMounted && (not requiresGlobal || matches globalMounted)

    let initial =
        { Generation = 0
          Pending = None
          LastCommitted = None }

    let beginCandidate (state: RuntimeState) (gate: TaProjectionCommitGateState) =
        let generation = gate.Generation + 1
        { gate with
            Generation = generation
            Pending = Some { Generation = generation; State = state } },
        generation

    let pendingGenerationFor (state: RuntimeState) (gate: TaProjectionCommitGateState) =
        match gate.Pending with
        | Some candidate when sameProjectionState candidate.State state -> Some candidate.Generation
        | _ -> None

    let tryCommit
        (currentRuntimeState: RuntimeState)
        generation
        (candidateState: RuntimeState)
        (gate: TaProjectionCommitGateState)
        =
        match gate.Pending with
        | Some candidate
            when generation = candidate.Generation
                 && generation = gate.Generation
                 && sameProjectionState candidate.State candidateState
                 && sameProjectionState currentRuntimeState candidateState ->
            let currentKey = key currentRuntimeState
            let committed =
                if gate.LastCommitted |> Option.exists (sameProjectionKey currentKey) then None
                else Some currentRuntimeState
            { gate with
                Pending = None
                LastCommitted = Some currentKey },
            committed
        | _ -> gate, None

[<JavaScript; RequireQualifiedAccess>]
module TaPointActivation =
    [<Literal>]
    let Schema = "ta-point-activation.v1"

    [<Literal>]
    let EventName = "ptcs-dynamic-ta-point-activated-v1"

    [<Literal>]
    let SchemaV2 = "ta-point-activation.v2"

    [<Literal>]
    let EventNameV2 = "ptcs-dynamic-ta-point-activated-v2"

    [<Literal>]
    let SurfaceAttribute = "data-ptcs-ta-point-surface"

    [<Literal>]
    let TraceAttribute = "data-ptcs-ta-trace-id"

    [<Literal>]
    let SurfaceSelector = "[data-ptcs-ta-point-surface='true']"

    let tryCreate lastCommitted (state: RuntimeState) baseRowId (hit: TaPointHitCandidate) =
        let current = ProjectionCommitGate.key state
        if
            lastCommitted <> Some current
            || String.IsNullOrWhiteSpace baseRowId
            || String.IsNullOrWhiteSpace hit.RowId
            || String.IsNullOrWhiteSpace hit.TraceId
            || String.IsNullOrWhiteSpace hit.DataRef
            || String.IsNullOrWhiteSpace hit.EventTimeUtc
            || String.IsNullOrWhiteSpace hit.TraceKind
            || String.IsNullOrWhiteSpace hit.Component
        then
            None
        else
            Some
                { Schema = Schema
                  Identity = state.Identity
                  CanvasInstanceId = state.Identity.CanvasInstanceId
                  DocumentRevision = state.DocumentRevision
                  DataRevision = state.DataRevision
                  LastTransportSequence = state.LastTransportSequence
                  CoverageIdentity = current.CoverageIdentity
                  CoverageRevision = current.CoverageRevision
                  QueryGeneration = current.QueryGeneration
                  BaseRowId = baseRowId
                  RowId = hit.RowId
                  TraceId = hit.TraceId
                  DataRef = hit.DataRef
                  EventTimeUtc = hit.EventTimeUtc
                  TraceKind = hit.TraceKind
                  Component = hit.Component }

    let tryCreateV2 lastCommitted (state: RuntimeState) baseRowId (hit: TaPointHitCandidate) (candidates: TaPointHitCandidate array) =
        tryCreate lastCommitted state baseRowId hit
        |> Option.bind (fun legacy ->
            let sameTimestampSeries =
                candidates
                |> Array.filter (fun candidate ->
                    candidate.RowId = hit.RowId
                    && candidate.EventTimeUtc = hit.EventTimeUtc
                    && not (String.IsNullOrWhiteSpace candidate.TraceId)
                    && not (String.IsNullOrWhiteSpace candidate.DataRef)
                    && not (String.IsNullOrWhiteSpace candidate.TraceKind)
                    && not (String.IsNullOrWhiteSpace candidate.Component))
                |> Array.distinctBy (fun candidate -> candidate.TraceId, candidate.DataRef, candidate.Component)
                |> Array.map (fun candidate ->
                    { TraceId = candidate.TraceId
                      DataRef = candidate.DataRef
                      TraceKind = candidate.TraceKind
                      Component = candidate.Component
                      ScaleKey = candidate.ScaleKey
                      Value = candidate.Value })
            if sameTimestampSeries.Length = 0 then
                None
            else
                Some
                    { Schema = SchemaV2
                      Identity = legacy.Identity
                      CanvasInstanceId = legacy.CanvasInstanceId
                      DocumentRevision = legacy.DocumentRevision
                      DataRevision = legacy.DataRevision
                      LastTransportSequence = legacy.LastTransportSequence
                      CoverageIdentity = legacy.CoverageIdentity
                      CoverageRevision = legacy.CoverageRevision
                      QueryGeneration = legacy.QueryGeneration
                      BaseRowId = legacy.BaseRowId
                      RowId = legacy.RowId
                      TraceId = legacy.TraceId
                      DataRef = legacy.DataRef
                      EventTimeUtc = legacy.EventTimeUtc
                      TraceKind = legacy.TraceKind
                      Component = legacy.Component
                      ScaleKey = hit.ScaleKey
                      Value = hit.Value
                      SameTimestampSeries = sameTimestampSeries })

[<JavaScript; RequireQualifiedAccess>]
module EditorMutationGate =
    let sameBinding (expected: TaRowEditorBinding) (actual: TaRowEditorBinding) =
        match TaRowEditorBinding.validate expected, TaRowEditorBinding.validate actual with
        | Ok expected, Ok actual when expected.TemplateKey = actual.TemplateKey ->
            let inputs binding =
                DynamicEditorValidation.nonNull binding.Values
                |> Array.map (fun input -> input.Path, input.Value)
                |> Map.ofArray
            inputs expected = inputs actual
        | _ -> false

    let authoritativeDocumentAdvanced
        (baseIdentity: RuntimeIdentity)
        baseDocumentRevision
        (currentIdentity: RuntimeIdentity)
        currentDocumentRevision
        bindingMatches =
        bindingMatches
        && (currentIdentity <> baseIdentity || currentDocumentRevision > baseDocumentRevision)

    let completedFeedback
        ((baseIdentity, baseRevision, targetRowId, priorRowIds, expectedBinding): RuntimeIdentity * int64 * string option * Set<string> * TaRowEditorBinding)
        currentIdentity
        (document: TaWorkspaceDocument)
        currentRevision =
        let bindingMatches row =
            TaRowEditorBinding.tryFind row
            |> Result.toOption
            |> Option.flatten
            |> Option.exists (sameBinding expectedBinding)
        let matched =
            match targetRowId with
            | Some rowId -> document.Rows |> Array.tryFind (fun row -> row.RowId = rowId) |> Option.exists bindingMatches
            | None -> document.Rows |> Array.exists (fun row -> not (Set.contains row.RowId priorRowIds) && bindingMatches row)
        if authoritativeDocumentAdvanced baseIdentity baseRevision currentIdentity currentRevision matched then
            Some(if targetRowId.IsSome then "Row updated." else "Row added.")
        else None

type TaRowHeightBounds =
    { Minimum: int
      Maximum: int
      DefaultHeight: int }

[<RequireQualifiedAccess>]
type TaCoverageDirection =
    | Earlier
    | Later

[<RequireQualifiedAccess>]
type TaLoadedCoverageEdge =
    | Start
    | End

[<RequireQualifiedAccess>]
type TaQueryViewportSelection =
    | NotRequested
    | Selected of TaVisibleWindow
    | NoIntersection
    | Invalid of string
    | Stale

[<RequireQualifiedAccess>]
type TaAcceptedQueryViewportSettlement =
    | AwaitAuthoritativeFrame
    | Settled of TaQueryViewportSelection

[<JavaScript; RequireQualifiedAccess>]
module TaWindowDrag =
    [<Literal>]
    let Move = "move"

    [<Literal>]
    let ResizeLeft = "resize-left"

    [<Literal>]
    let ResizeRight = "resize-right"

    [<Literal>]
    let SelectRange = "select-range"

type TaCursorValue =
    { Label: string
      Value: string }

type TaCursorSnapshot =
    { VisibleIndex: int
      Timestamp: string
      Values: TaCursorValue array }

type TaVisibleEventRange =
    { BaseRowId: string
      StartEventTimeUtc: string
      EndEventTimeExclusiveUtc: string }

type TaStatusPresentation =
    { Freshness: TaFreshness
      Label: string
      Watermark: string option
      Quality: string option
      Error: string option }

type TaQueryDraft =
    { SourceId: string
      Instrument: string
      IntervalMinutes: string
      FromUtc: string
      ToUtcExclusive: string
      IncludePartial: bool }

type TaWorkspaceBootstrapPresentation =
    { State: string
      Title: string
      Detail: string
      IsError: bool }

[<JavaScript; RequireQualifiedAccess>]
module RendererModel =

    let traceColor traceIndex (trace: TaTraceSpec) =
        let palette = [| "#2764b0"; "#9b5b24"; "#6a4ca3"; "#0f766e"; "#b45309"; "#be185d"; "#475569"; "#0891b2" |]
        if String.IsNullOrWhiteSpace trace.Color then palette[traceIndex % palette.Length] else trace.Color

    let traceLegendColors candleText traceIndex (trace: TaTraceSpec) =
        let color = traceColor traceIndex trace
        match trace.Kind with
        | TaTraceKind.Candlestick -> candleText, candleText
        | TaTraceKind.Histogram ->
            TaHistogramTraceOptionsCodec.tryDecode trace.Options
            |> Option.map (fun style -> style.PositiveColor, style.NegativeColor)
            |> Option.defaultValue (color, color)
        | _ -> color, color

    let legendColorForValue (positiveColor, negativeColor) (valueText: string) =
        match Double.TryParse valueText with
        | true, value when value < 0.0 -> negativeColor
        | _ -> positiveColor

    [<Literal>]
    let ScheduledWorkBudgetMilliseconds = 4.0

    [<Literal>]
    let InitialScheduledWorkBudgetMilliseconds = 16.0

    [<Literal>]
    let ScheduledWorkMaximumCount = 64

    let preparationWorkBudget isInitial =
        if isInitial then InitialScheduledWorkBudgetMilliseconds
        else ScheduledWorkBudgetMilliseconds

    [<Literal>]
    let MainPlotDragThresholdCssPixels = 4.0

    let yAxisValueText (value: float) =
        if Double.IsNaN value || Double.IsInfinity value then string value
        else
            let magnitude = abs value
            // Round display text only, with symmetric half-up behavior in .NET and JS.
            // Doubles at this magnitude are already integral; avoid overflowing the scale.
            let roundedMagnitude =
                if magnitude >= 1e16 then magnitude
                else Math.Floor(magnitude * 100.0 + 0.5) / 100.0
            let rounded =
                if roundedMagnitude = 0.0 then 0.0
                elif value < 0.0 then -roundedMagnitude
                else roundedMagnitude
            sprintf "%.2f" rounded

    let yAxisTickValues tickCount low high =
        if
            tickCount < 2
            || Double.IsNaN low
            || Double.IsInfinity low
            || Double.IsNaN high
            || Double.IsInfinity high
        then
            [||]
        else
            let lower = min low high
            let upper = max low high
            let denominator = float (tickCount - 1)
            Array.init tickCount (fun index -> upper - (upper - lower) * float index / denominator)

    let priceYAxisTickValues tickSize low high =
        let finite value = not (Double.IsNaN value || Double.IsInfinity value)
        if not (finite tickSize && tickSize > 0.0 && finite low && finite high) then [||]
        else
            let firstUnit = Math.Ceiling(min low high / tickSize)
            let lastUnit = Math.Floor(max low high / tickSize)
            let span = lastUnit - firstUnit
            if not (finite firstUnit && finite lastUnit && finite span) || span < 0.0 then [||]
            else
                let minimumCount = int (min 8.0 (span + 1.0))
                let candidates =
                    [| yield 1.0
                       for count in [| 8; 9; 10 |] do
                           let step = span / float (count - 1)
                           yield max 1.0 (Math.Floor step)
                           yield max 1.0 (Math.Ceiling step) |]
                    |> Array.distinct
                    |> Array.map (fun step ->
                        let count = int (min 10.0 (Math.Floor(span / step) + 1.0))
                        step, count)
                let step, count =
                    candidates
                    |> Array.minBy (fun (step, count) ->
                        count < minimumCount, -(float (count - 1) * step), abs(count - 9), step)
                let start = firstUnit + Math.Floor((span - float (count - 1) * step) / 2.0)
                Array.init count (fun index -> (start + float (count - 1 - index) * step) * tickSize)

    let priceYAxisTickSize instrument yBounds (traces: TaTraceSpec array) =
        if not (String.IsNullOrWhiteSpace instrument)
           && instrument.Trim().ToUpper() = "ES"
           && yBounds = (None, None)
           && (traces |> Array.exists (fun trace -> trace.Visible && trace.Kind = TaTraceKind.Candlestick))
        then Some 0.25
        else None

    let stickyOverviewTop viewportTop slotBottom scopeBottom overviewHeight =
        let finite value = not (Double.IsNaN value || Double.IsInfinity value)
        if not ([ viewportTop; slotBottom; scopeBottom; overviewHeight ] |> List.forall finite)
           || overviewHeight <= 0.0 || slotBottom - overviewHeight >= viewportTop || scopeBottom <= viewportTop then
            None
        else
            Some(min viewportTop (scopeBottom - overviewHeight))

    let tryYAxisCursorValue top plotHeight low high pointerY =
        let finite value = not (Double.IsNaN value || Double.IsInfinity value)
        if
            plotHeight <= 0.0
            || not (finite top && finite plotHeight && finite low && finite high && finite pointerY)
        then
            None
        else
            let lower = min low high
            let upper = max low high
            let ratio = (pointerY - top) / plotHeight |> max 0.0 |> min 1.0
            Some(upper - (upper - lower) * ratio)

    let toggleChartGuideTool requested current =
        if current = Some requested then None else Some requested

    let chartGuideToolKey = function
        | TaChartGuideTool.Vertical -> "vertical"
        | TaChartGuideTool.Horizontal -> "horizontal"
        | TaChartGuideTool.Cross -> "cross"

    let chartGuideAxes rowId (guide: TaChartGuide) =
        guide.Tool <> TaChartGuideTool.Horizontal,
        guide.RowId = rowId && guide.Tool <> TaChartGuideTool.Vertical

    let tryChartGuideY top plotHeight low high value =
        let finite number = not (Double.IsNaN number || Double.IsInfinity number)
        let lower, upper = min low high, max low high
        if not (finite top && finite plotHeight && finite low && finite high && finite value)
           || plotHeight <= 0.0 || value < lower || value > upper then None
        elif lower = upper then Some(top + plotHeight / 2.0)
        else Some(top + (upper - value) / (upper - lower) * plotHeight)

    let mainPlotPanDelta visibleCount trackWidth startClientX currentClientX =
        if
            visibleCount <= 0
            || trackWidth <= 0.0
            || Double.IsNaN trackWidth
            || Double.IsInfinity trackWidth
            || Double.IsNaN startClientX
            || Double.IsInfinity startClientX
            || Double.IsNaN currentClientX
            || Double.IsInfinity currentClientX
        then
            0
        else
            let delta = (startClientX - currentClientX) * float visibleCount / trackWidth
            if delta >= 0.0 then
                int (Math.Floor(delta + 0.5))
            else
                int (Math.Ceiling(delta - 0.5))

    let mainPlotRangePreviewBounds trackWidth startX currentX =
        let finite value = not (Double.IsNaN value || Double.IsInfinity value)
        if trackWidth <= 0.0 || not (finite trackWidth && finite startX && finite currentX) then
            0.0, 0.0
        else
            let clampX value = max 0.0 (min trackWidth value)
            let boundedStart = clampX startX
            let boundedCurrent = clampX currentX
            min boundedStart boundedCurrent, abs (boundedCurrent - boundedStart)

    let toggleMainPlotInteractionMode mode =
        match mode with
        | TaMainPlotInteractionMode.Cursor -> TaMainPlotInteractionMode.Resize
        | TaMainPlotInteractionMode.Resize -> TaMainPlotInteractionMode.Cursor

    let mainPlotInteractionDrag mode (_trackWidth: float) (_pointerX: float) =
        match mode with
        | TaMainPlotInteractionMode.Cursor -> TaWindowDrag.Move
        | TaMainPlotInteractionMode.Resize -> TaWindowDrag.SelectRange

    let mainPlotDragExceededThreshold threshold startClientX currentClientX =
        threshold >= 0.0
        && not (Double.IsNaN startClientX || Double.IsInfinity startClientX)
        && not (Double.IsNaN currentClientX || Double.IsInfinity currentClientX)
        && abs (currentClientX - startClientX) >= threshold

    let tryNearestPointHit clientX clientY (candidates: TaPointHitCandidate array) =
        let finite value = not (Double.IsNaN value || Double.IsInfinity value)
        if not (finite clientX && finite clientY) then
            None
        else
            candidates
            |> Array.indexed
            |> Array.choose (fun (index, candidate) ->
                let minimumY = min candidate.MinimumY candidate.MaximumY
                let maximumY = max candidate.MinimumY candidate.MaximumY
                if
                    String.IsNullOrWhiteSpace candidate.RowId
                    || String.IsNullOrWhiteSpace candidate.TraceId
                    || String.IsNullOrWhiteSpace candidate.DataRef
                    || String.IsNullOrWhiteSpace candidate.EventTimeUtc
                    || String.IsNullOrWhiteSpace candidate.TraceKind
                    || String.IsNullOrWhiteSpace candidate.Component
                    || not (finite candidate.X && finite minimumY && finite maximumY)
                then
                    None
                else
                    let deltaX = candidate.X - clientX
                    let deltaY =
                        if clientY < minimumY then minimumY - clientY
                        elif clientY > maximumY then clientY - maximumY
                        else 0.0
                    Some(deltaX * deltaX + deltaY * deltaY, index, candidate))
            |> Array.sortBy (fun (distance, index, _) -> distance, index)
            |> Array.tryHead
            |> Option.map (fun (_, _, candidate) -> candidate)

    let tryNearestPointHitForTrace preferredTraceId clientX clientY (candidates: TaPointHitCandidate array) =
        let preferredCandidates =
            if String.IsNullOrWhiteSpace preferredTraceId then
                [||]
            else
                candidates
                |> Array.filter (fun candidate -> candidate.TraceId = preferredTraceId)

        match tryNearestPointHit clientX clientY preferredCandidates with
        | Some hit -> Some hit
        | None -> tryNearestPointHit clientX clientY candidates

    let emptyWorkSchedulingMetrics =
        { WorkCount = 0; TurnCount = 0
          WorkMilliseconds = 0.0; QueueMilliseconds = 0.0; WallMilliseconds = 0.0
          MaximumTurnMilliseconds = 0.0; PendingCount = 0 }

    /// Keeps existing atomic work units ordered while yielding by both elapsed work and count.
    let createBudgetedWorkScheduler
        (maximumMilliseconds: float)
        (maximumWorkCount: int)
        (requestTurn: (unit -> unit) -> unit)
        (now: unit -> float)
        (onTurnCompleted: TaWorkSchedulingMetrics -> unit)
        =
        if maximumMilliseconds <= 0.0 || Double.IsNaN maximumMilliseconds || Double.IsInfinity maximumMilliseconds then
            invalidArg "maximumMilliseconds" "The work budget must be positive and finite."
        if maximumWorkCount <= 0 then
            invalidArg "maximumWorkCount" "The work count budget must be positive."
        let pending = ResizeArray<float * (unit -> unit)>()
        let mutable scheduled = false
        let mutable startedAt: float option = None
        let mutable workCount = 0
        let mutable turnCount = 0
        let mutable workMilliseconds = 0.0
        let mutable queueMilliseconds = 0.0
        let mutable maximumTurnMilliseconds = 0.0
        let rec requestIfNeeded () =
            if not scheduled && pending.Count > 0 then
                scheduled <- true
                requestTurn flush
        and flush () =
            let turnStarted = now ()
            let mutable completed = 0
            turnCount <- turnCount + 1
            try
                while pending.Count > 0
                      && completed < maximumWorkCount
                      && (completed = 0 || now () - turnStarted < maximumMilliseconds) do
                    let queuedAt, work = pending[0]
                    pending.RemoveAt 0
                    let workStarted = now ()
                    queueMilliseconds <- queueMilliseconds + max 0.0 (workStarted - queuedAt)
                    work ()
                    workMilliseconds <- workMilliseconds + max 0.0 (now () - workStarted)
                    completed <- completed + 1
                    workCount <- workCount + 1
                let finishedAt = now ()
                maximumTurnMilliseconds <- max maximumTurnMilliseconds (max 0.0 (finishedAt - turnStarted))
                onTurnCompleted
                    { WorkCount = workCount
                      TurnCount = turnCount
                      WorkMilliseconds = workMilliseconds
                      QueueMilliseconds = queueMilliseconds
                      WallMilliseconds = max 0.0 (finishedAt - Option.defaultValue finishedAt startedAt)
                      MaximumTurnMilliseconds = maximumTurnMilliseconds
                      PendingCount = pending.Count }
                scheduled <- false
                requestIfNeeded ()
            with _ ->
                pending.Clear()
                scheduled <- false
                reraise ()
        fun work ->
            let queuedAt = now ()
            if startedAt.IsNone then startedAt <- Some queuedAt
            pending.Add(queuedAt, work)
            requestIfNeeded ()

    [<Literal>]
    let TemporalPointTypeKey = "_type"

    [<Literal>]
    let TemporalPointTypeValue = "temporal-point.v1"

    [<Literal>]
    let TemporalAxisTypeValue = "temporal-axis.v1"

    [<Literal>]
    let TemporalSeriesTypeValue = "temporal-series.v1"

    let isOverlayTraceKind = function
        | TaTraceKind.Marker
        | TaTraceKind.OverviewStripe -> true
        | _ -> false

    let clamp minimum maximum value = max minimum (min maximum value)

    let rowHeightBounds (row: TaRowSpec) (traces: TaTraceSpec array) =
        let hasCandles = traces |> Array.exists (fun trace -> trace.Kind = TaTraceKind.Candlestick)
        if hasCandles then
            { Minimum = 180
              Maximum = 720
              DefaultHeight = clamp 180 250 (int (Math.Round(250.0 * row.HeightWeight))) }
        else
            { Minimum = 96
              Maximum = 480
              DefaultHeight = clamp 96 250 (int (Math.Round(112.0 * row.HeightWeight))) }

    let rowHeightStorageKey (CanvasInstanceId canvasInstanceId) rowId = canvasInstanceId + ":" + rowId

    let workspaceBootstrapPresentation (state: RuntimeState) =
        match state.LastError with
        | Some error when not error.Recoverable ->
            { State = "unavailable"
              Title = "TA workspace unavailable"
              Detail = error.ReasonCode + ": " + error.Message
              IsError = true }
        | Some error ->
            { State = "recovering"
              Title = "Restoring TA workspace"
              Detail = error.ReasonCode + ": " + error.Message
              IsError = false }
        | None ->
            match state.Poll with
            | RuntimePollState.Unmounted ->
                { State = "preparing"
                  Title = "Preparing TA workspace"
                  Detail = "Waiting for the workspace channel to mount."
                  IsError = false }
            | RuntimePollState.MountedIdle ->
                { State = "connecting"
                  Title = "Connecting TA workspace"
                  Detail = "Waiting for the initial workspace document."
                  IsError = false }
            | RuntimePollState.Backoff _ ->
                { State = "retrying"
                  Title = "Restoring TA workspace"
                  Detail = "A reconnect attempt is scheduled."
                  IsError = false }
            | RuntimePollState.PausedForResync ->
                { State = "resyncing"
                  Title = "Resynchronizing TA workspace"
                  Detail = "Requesting a full workspace document."
                  IsError = false }
            | RuntimePollState.Disposed ->
                { State = "closed"
                  Title = "TA workspace closed"
                  Detail = "Open the page again to reconnect."
                  IsError = false }
            | RuntimePollState.Ready
            | RuntimePollState.PollInFlight
            | RuntimePollState.Suspended ->
                { State = "loading"
                  Title = "Loading TA workspace"
                  Detail = "Waiting for the workspace document."
                  IsError = false }

    let tryObject = function
        | SduiValue.Object value -> Some value
        | _ -> None

    let tryText = function
        | SduiValue.Text value -> Some value
        | _ -> None

    let tryNumber = function
        | SduiValue.Number value -> Some value
        | _ -> None

    let tryBool = function
        | SduiValue.Bool value -> Some value
        | _ -> None

    let objectField name value =
        value |> Map.tryFind name

    let objectText name value =
        objectField name value |> Option.bind tryText

    let objectNumber name value =
        objectField name value |> Option.bind tryNumber

    let requiredObjectText name value =
        objectText name value
        |> Option.filter (String.IsNullOrWhiteSpace >> not)

    let tryTemporalPoint value =
        value
        |> tryObject
        |> Option.bind (fun fields ->
            if objectText TemporalPointTypeKey fields <> Some TemporalPointTypeValue then
                None
            else
                match
                    requiredObjectText "sourceIntervalId" fields,
                    requiredObjectText "scaleKey" fields,
                    requiredObjectText "intervalStartUtc" fields,
                    requiredObjectText "intervalEndUtc" fields,
                    requiredObjectText "observedThroughUtc" fields,
                    requiredObjectText "finality" fields,
                    requiredObjectText "projection" fields
                with
                | Some sourceIntervalId, Some scaleKey, Some intervalStartUtc, Some intervalEndUtc, Some observedThroughUtc, Some finality, Some projection ->
                    let metadata =
                        { SourceIntervalId = sourceIntervalId
                          ScaleKey = scaleKey
                          IntervalStartUtc = intervalStartUtc
                          IntervalEndUtc = intervalEndUtc
                          EventTimeUtc = None
                          ObservedThroughUtc = observedThroughUtc
                          AvailableAtUtc = requiredObjectText "availableAtUtc" fields
                          Finality = finality
                          Projection = projection
                          Quality = requiredObjectText "quality" fields }
                    let payload =
                        match Map.tryFind "value" fields with
                        | Some SduiValue.Null
                        | None -> None
                        | Some item -> Some item
                    Some(metadata, payload)
                | _ -> None)

    let pointPayload value =
        match tryTemporalPoint value with
        | Some(metadata, payload) -> Some metadata, payload
        | None -> None, Some value

    let nonNegativeInteger name fields =
        objectNumber name fields
        |> Option.filter (fun value -> value >= 0.0 && value = Math.Truncate value)

    let tryTemporalAxisPoint value =
        value
        |> tryObject
        |> Option.bind (fun fields ->
            match
                nonNegativeInteger "position" fields,
                requiredObjectText "sourceIntervalId" fields,
                requiredObjectText "scaleKey" fields,
                requiredObjectText "intervalStartUtc" fields,
                requiredObjectText "intervalEndUtc" fields,
                requiredObjectText "observedThroughUtc" fields,
                requiredObjectText "finality" fields,
                requiredObjectText "projection" fields
            with
            | Some position, Some sourceIntervalId, Some scaleKey, Some intervalStartUtc, Some intervalEndUtc, Some observedThroughUtc, Some finality, Some projection ->
                Some(
                    position,
                    { SourceIntervalId = sourceIntervalId
                      ScaleKey = scaleKey
                      IntervalStartUtc = intervalStartUtc
                      IntervalEndUtc = intervalEndUtc
                      EventTimeUtc = requiredObjectText "eventTimeUtc" fields
                      ObservedThroughUtc = observedThroughUtc
                      AvailableAtUtc = requiredObjectText "availableAtUtc" fields
                      Finality = finality
                      Projection = projection
                      Quality = requiredObjectText "quality" fields })
            | _ -> None)

    let tryTemporalAxisRaw value =
        value
        |> tryObject
        |> Option.bind (fun fields ->
            if objectText TemporalPointTypeKey fields <> Some TemporalAxisTypeValue then None
            else
                match requiredObjectText "axisRef" fields, nonNegativeInteger "revision" fields, Map.tryFind "points" fields with
                | Some axisRef, Some revision, Some(SduiValue.Array points) ->
                    Some(axisRef, revision, points)
                | _ -> None)

    let tryTemporalAxis value =
        tryTemporalAxisRaw value
        |> Option.bind (fun (axisRef, revision, points) ->
            let decoded = points |> Array.choose tryTemporalAxisPoint
            if decoded.Length <> points.Length then None
            else Some(axisRef, revision, decoded |> Map.ofArray))

    let tryTemporalSeriesPoint value =
        value
        |> tryObject
        |> Option.bind (fun values ->
            match nonNegativeInteger "position" values, Map.tryFind "value" values with
            | Some position, Some payload -> Some(position, payload)
            | _ -> None)

    let tryTemporalSeriesRaw value =
        value
        |> tryObject
        |> Option.bind (fun fields ->
            if objectText TemporalPointTypeKey fields <> Some TemporalSeriesTypeValue then None
            else
                match requiredObjectText "axisRef" fields, nonNegativeInteger "axisRevision" fields, Map.tryFind "points" fields with
                | Some axisRef, Some revision, Some(SduiValue.Array points) ->
                    Some(axisRef, revision, points)
                | _ -> None)

    let tryTemporalSeries value =
        tryTemporalSeriesRaw value
        |> Option.bind (fun (axisRef, revision, points) ->
            let decoded = points |> Array.choose tryTemporalSeriesPoint
            if decoded.Length <> points.Length then None
            else Some(axisRef, revision, decoded))

    [<Inline "$left === $right">]
    let sameReference (left: obj) (right: obj) = Object.ReferenceEquals(left, right)

    let tryReuseCoverageOnlyPreparedData previousDefaultView nextDefaultView (previous: TaPreparedRendererData) data =
        let isCoverageMetadata value =
            match value with
            | SduiValue.Object fields ->
                objectText "schema" fields = Some TaLoadedCoverageCodec.Schema
                && (tryTemporalAxisRaw value |> Option.isNone)
                && (tryTemporalSeriesRaw value |> Option.isNone)
            | _ -> false

        match TaLoadedCoverageCodec.tryDataRef previousDefaultView, TaLoadedCoverageCodec.tryDataRef nextDefaultView with
        | Ok(Some previousRef), Ok(Some nextRef) when previousRef = nextRef && previous.RawData.Count = Map.count data ->
            match Map.tryFind previousRef previous.RawData, Map.tryFind nextRef data with
            | Some previousCoverage, Some nextCoverage when isCoverageMetadata previousCoverage && isCoverageMetadata nextCoverage ->
                let onlyCoverageChanged =
                    data
                    |> Map.forall (fun dataRef value ->
                        match Map.tryFind dataRef previous.RawData with
                        | Some previousValue -> dataRef = nextRef || sameReference (box previousValue) (box value)
                        | None -> false)
                if onlyCoverageChanged then
                    Some { previous with RawData = data }
                else None
            | _ -> None
        | _ -> None

    let sharedPrefixLength (left: SduiValue array) (right: SduiValue array) =
        let limit = min left.Length right.Length
        let mutable index = 0
        while index < limit && sameReference (box left[index]) (box right[index]) do
            index <- index + 1
        index

    let resolveTemporalPoints axisPoints rawPoints =
        rawPoints
        |> Array.choose (fun point ->
            tryTemporalSeriesPoint point
            |> Option.bind (fun (position, payload) ->
                Map.tryFind position axisPoints
                |> Option.map (fun temporal -> { Payload = Some payload; Temporal = Some temporal })))

    let prepareAxis value =
        tryTemporalAxisRaw value
        |> Option.bind (fun (axisRef, revision, rawPoints) ->
            let decoded = rawPoints |> Array.choose tryTemporalAxisPoint
            if decoded.Length <> rawPoints.Length then None
            else
                Some(
                    axisRef,
                    { Revision = revision
                      RawPoints = rawPoints
                      Points = decoded |> Map.ofArray }))

    let updateAxis previous value =
        match tryTemporalAxisRaw value with
        | None -> None
        | Some(axisRef, revision, rawPoints) ->
            match Map.tryFind axisRef previous.ResolvedAxes with
            | Some oldAxis when sameReference (box oldAxis.RawPoints) (box rawPoints) ->
                Some(
                    axisRef,
                    { oldAxis with Revision = revision },
                    Some Set.empty)
            | Some oldAxis ->
                let prefix = sharedPrefixLength oldAxis.RawPoints rawPoints
                let incrementalShape =
                    prefix = min oldAxis.RawPoints.Length rawPoints.Length
                    || oldAxis.RawPoints.Length = rawPoints.Length
                if incrementalShape then
                    let oldSuffix = oldAxis.RawPoints |> Array.skip prefix |> Array.choose tryTemporalAxisPoint
                    let newSuffix = rawPoints |> Array.skip prefix |> Array.choose tryTemporalAxisPoint
                    if oldSuffix.Length = oldAxis.RawPoints.Length - prefix
                       && newSuffix.Length = rawPoints.Length - prefix then
                        let changedPositions =
                            Array.append (oldSuffix |> Array.map fst) (newSuffix |> Array.map fst)
                            |> Set.ofArray
                        let points =
                            oldSuffix
                            |> Array.fold (fun state (position, _) -> Map.remove position state) oldAxis.Points
                            |> fun state -> newSuffix |> Array.fold (fun current (position, metadata) -> Map.add position metadata current) state
                        Some(
                            axisRef,
                            { Revision = revision
                              RawPoints = rawPoints
                              Points = points },
                            Some changedPositions)
                    else
                        prepareAxis value |> Option.map (fun (key, axis) -> key, axis, None)
                else
                    prepareAxis value |> Option.map (fun (key, axis) -> key, axis, None)
            | None -> prepareAxis value |> Option.map (fun (key, axis) -> key, axis, None)

    let tryFindTemporalPointIndex (position: float) (rawPoints: SduiValue array) =
        let rec search low high =
            if low > high then None
            else
                let middle = low + ((high - low) / 2)
                match tryTemporalSeriesPoint rawPoints.[middle] with
                | Some(candidate, _) when candidate = position -> Some middle
                | Some(candidate, _) when candidate < position -> search (middle + 1) high
                | Some _ -> search low (middle - 1)
                | None -> None
        search 0 (rawPoints.Length - 1)

    let updateTemporalSeries
        (previousRaw: SduiValue array)
        (previousResolved: TaResolvedSeriesPoint array)
        (rawPoints: SduiValue array)
        (axisPoints: Map<float, TaTemporalPointPresentation>)
        (changedAxisPositions: Set<float> option) =
        let full () = resolveTemporalPoints axisPoints rawPoints
        let baseResolved =
            if previousResolved.Length <> previousRaw.Length then full ()
            elif sameReference (box previousRaw) (box rawPoints) then previousResolved
            else
                let prefix = sharedPrefixLength previousRaw rawPoints
                let incrementalShape = prefix = min previousRaw.Length rawPoints.Length || previousRaw.Length = rawPoints.Length
                if not incrementalShape then full ()
                else
                    let suffix = rawPoints |> Array.skip prefix |> resolveTemporalPoints axisPoints
                    if suffix.Length <> rawPoints.Length - prefix then full ()
                    else Array.append (previousResolved |> Array.take prefix) suffix

        match changedAxisPositions with
        | Some positions when not positions.IsEmpty && baseResolved.Length = rawPoints.Length ->
            let next = Array.copy baseResolved
            for position in positions do
                match tryFindTemporalPointIndex position rawPoints with
                | Some index ->
                    match tryTemporalSeriesPoint rawPoints.[index], Map.tryFind position axisPoints with
                    | Some(_, payload), Some temporal ->
                        next[index] <- { Payload = Some payload; Temporal = Some temporal }
                    | _ -> ()
                | None -> ()
            next
        | Some _ -> baseResolved
        | None -> full ()

    let updateInlineSeries
        (previousRaw: SduiValue array)
        (previousResolved: TaResolvedSeriesPoint array)
        (rawPoints: SduiValue array) =
        let mapPoint item =
            let temporal, payload = pointPayload item
            { Payload = payload; Temporal = temporal }
        if sameReference (box previousRaw) (box rawPoints) then previousResolved
        elif previousResolved.Length <> previousRaw.Length then rawPoints |> Array.map mapPoint
        else
            let prefix = sharedPrefixLength previousRaw rawPoints
            let incrementalShape = prefix = min previousRaw.Length rawPoints.Length || previousRaw.Length = rawPoints.Length
            if not incrementalShape then rawPoints |> Array.map mapPoint
            else Array.append (previousResolved |> Array.take prefix) (rawPoints |> Array.skip prefix |> Array.map mapPoint)

    let prepareData data =
        let axes =
            data
            |> Map.toArray
            |> Array.choose (fun (_, value) ->
                prepareAxis value)
            |> Map.ofArray

        let resolved =
            data
            |> Map.toArray
            |> Array.choose (fun (dataRef, value) ->
                match value with
                | SduiValue.Array values ->
                    values
                    |> Array.map (fun item ->
                        let temporal, payload = pointPayload item
                        { Payload = payload; Temporal = temporal })
                    |> fun points -> Some(dataRef, points)
                | _ ->
                    match tryTemporalSeries value with
                    | Some(axisRef, axisRevision, points) ->
                        match Map.tryFind axisRef axes with
                        | Some axis when axis.Revision = axisRevision ->
                            points
                            |> Array.choose (fun (position, payload) ->
                                Map.tryFind position axis.Points
                                |> Option.map (fun temporal -> { Payload = Some payload; Temporal = Some temporal }))
                            |> fun resolvedPoints -> Some(dataRef, resolvedPoints)
                        | _ -> Some(dataRef, [||])
                    | None -> None)
            |> Map.ofArray

        { RawData = data
          ResolvedAxes = axes
          ResolvedSeries = resolved }

    let prepareDataScheduled schedule data onCompleted =
        let entries = data |> Map.toArray
        let mutable axes = Map.empty
        let mutable resolved = Map.empty

        let rec prepareSeries index =
            if index >= entries.Length then
                onCompleted
                    { RawData = data
                      ResolvedAxes = axes
                      ResolvedSeries = resolved }
            else
                schedule (fun () ->
                    let dataRef, value = entries[index]
                    let next =
                        match value with
                        | SduiValue.Array values ->
                            values
                            |> Array.map (fun item ->
                                let temporal, payload = pointPayload item
                                { Payload = payload; Temporal = temporal })
                            |> Some
                        | _ ->
                            match tryTemporalSeries value with
                            | Some(axisRef, axisRevision, points) ->
                                match Map.tryFind axisRef axes with
                                | Some axis when axis.Revision = axisRevision ->
                                    points
                                    |> Array.choose (fun (position, payload) ->
                                        Map.tryFind position axis.Points
                                        |> Option.map (fun temporal -> { Payload = Some payload; Temporal = Some temporal }))
                                    |> Some
                                | _ -> Some [||]
                            | None -> None

                    match next with
                    | Some points -> resolved <- Map.add dataRef points resolved
                    | None -> ()
                    prepareSeries (index + 1))

        let rec prepareAxes index =
            if index >= entries.Length then
                prepareSeries 0
            else
                schedule (fun () ->
                    let _, value = entries[index]
                    match prepareAxis value with
                    | Some(axisRef, axis) -> axes <- Map.add axisRef axis axes
                    | None -> ()
                    prepareAxes (index + 1))

        prepareAxes 0

    let prepareDataIncremental previous data =
        let axisUpdates =
            data
            |> Map.toArray
            |> Array.choose (fun (_, value) -> updateAxis previous value)

        let axes =
            axisUpdates
            |> Array.map (fun (axisRef, axis, _) -> axisRef, axis)
            |> Map.ofArray

        let axisChanges =
            axisUpdates
            |> Array.map (fun (axisRef, _, changedPositions) -> axisRef, changedPositions)
            |> Map.ofArray

        let resolved =
            data
            |> Map.toArray
            |> Array.choose (fun (dataRef, value) ->
                match value with
                | SduiValue.Array rawPoints ->
                    match Map.tryFind dataRef previous.RawData, Map.tryFind dataRef previous.ResolvedSeries with
                    | Some(SduiValue.Array previousRaw), Some previousResolved ->
                        Some(dataRef, updateInlineSeries previousRaw previousResolved rawPoints)
                    | _ ->
                        rawPoints
                        |> Array.map (fun item ->
                            let temporal, payload = pointPayload item
                            { Payload = payload; Temporal = temporal })
                        |> fun points -> Some(dataRef, points)
                | _ ->
                    match tryTemporalSeriesRaw value with
                    | Some(axisRef, axisRevision, rawPoints) ->
                        match Map.tryFind axisRef axes with
                        | Some axis when axis.Revision = axisRevision ->
                            match Map.tryFind dataRef previous.RawData, Map.tryFind dataRef previous.ResolvedSeries with
                            | Some previousValue, Some previousResolved ->
                                match tryTemporalSeriesRaw previousValue with
                                | Some(previousAxisRef, _, previousRaw) when previousAxisRef = axisRef ->
                                    let changedAxisPositions = Map.tryFind axisRef axisChanges |> Option.defaultValue None
                                    Some(dataRef, updateTemporalSeries previousRaw previousResolved rawPoints axis.Points changedAxisPositions)
                                | _ -> Some(dataRef, resolveTemporalPoints axis.Points rawPoints)
                            | _ -> Some(dataRef, resolveTemporalPoints axis.Points rawPoints)
                        | _ -> Some(dataRef, [||])
                    | None -> None)
            |> Map.ofArray

        { RawData = data
          ResolvedAxes = axes
          ResolvedSeries = resolved }

    let prepareDataIncrementalScheduled schedule previous data onCompleted =
        let entries = data |> Map.toArray
        let mutable axes = Map.empty
        let mutable axisChanges = Map.empty
        let mutable resolved = Map.empty

        let rec prepareSeries index =
            if index >= entries.Length then
                onCompleted
                    { RawData = data
                      ResolvedAxes = axes
                      ResolvedSeries = resolved }
            else
                schedule (fun () ->
                    let dataRef, value = entries[index]
                    let next =
                        match value with
                        | SduiValue.Array rawPoints ->
                            match Map.tryFind dataRef previous.RawData, Map.tryFind dataRef previous.ResolvedSeries with
                            | Some(SduiValue.Array previousRaw), Some previousResolved ->
                                Some(updateInlineSeries previousRaw previousResolved rawPoints)
                            | _ ->
                                rawPoints
                                |> Array.map (fun item ->
                                    let temporal, payload = pointPayload item
                                    { Payload = payload; Temporal = temporal })
                                |> Some
                        | _ ->
                            match tryTemporalSeriesRaw value with
                            | Some(axisRef, axisRevision, rawPoints) ->
                                match Map.tryFind axisRef axes with
                                | Some axis when axis.Revision = axisRevision ->
                                    match Map.tryFind dataRef previous.RawData, Map.tryFind dataRef previous.ResolvedSeries with
                                    | Some previousValue, Some previousResolved ->
                                        match tryTemporalSeriesRaw previousValue with
                                        | Some(previousAxisRef, _, previousRaw) when previousAxisRef = axisRef ->
                                            let changedAxisPositions = Map.tryFind axisRef axisChanges |> Option.defaultValue None
                                            Some(updateTemporalSeries previousRaw previousResolved rawPoints axis.Points changedAxisPositions)
                                        | _ -> Some(resolveTemporalPoints axis.Points rawPoints)
                                    | _ -> Some(resolveTemporalPoints axis.Points rawPoints)
                                | _ -> Some [||]
                            | None -> None

                    match next with
                    | Some points -> resolved <- Map.add dataRef points resolved
                    | None -> ()
                    prepareSeries (index + 1))

        let rec prepareAxes index =
            if index >= entries.Length then
                prepareSeries 0
            else
                schedule (fun () ->
                    let _, value = entries[index]
                    match updateAxis previous value with
                    | Some(axisRef, axis, changedPositions) ->
                        axes <- Map.add axisRef axis axes
                        axisChanges <- Map.add axisRef changedPositions axisChanges
                    | None -> ()
                    prepareAxes (index + 1))

        prepareAxes 0

    let resolvedSeriesPrepared dataRef prepared =
        prepared.ResolvedSeries
        |> Map.tryFind dataRef
        |> Option.defaultValue [||]

    let resolvedSeries dataRef data =
        match Map.tryFind dataRef data with
        | Some(SduiValue.Array values) ->
            values
            |> Array.map (fun value ->
                let temporal, payload = pointPayload value
                { Payload = payload; Temporal = temporal })
        | Some value ->
            match tryTemporalSeries value with
            | Some(axisRef, axisRevision, points) ->
                match Map.tryFind axisRef data |> Option.bind tryTemporalAxis with
                | Some(encodedAxisRef, revision, axis) when encodedAxisRef = axisRef && revision = axisRevision ->
                    points
                    |> Array.choose (fun (position, payload) ->
                        Map.tryFind position axis
                        |> Option.map (fun temporal -> { Payload = Some payload; Temporal = Some temporal }))
                | _ -> [||]
            | None -> [||]
        | None -> [||]

    let queryDraft (values: Map<string, SduiValue>) =
        let textValue name =
            values
            |> Map.tryFind name
            |> Option.bind tryText
            |> Option.defaultValue ""

        let interval =
            values
            |> Map.tryFind "query.intervalMinutes"
            |> Option.bind tryNumber
            |> Option.map (int >> string)
            |> Option.defaultValue ""

        let includePartial =
            values
            |> Map.tryFind "query.includePartial"
            |> Option.bind tryBool
            |> Option.defaultValue true

        { SourceId = textValue "query.sourceId"
          Instrument = textValue "query.instrument"
          IntervalMinutes = interval
          FromUtc = textValue "query.fromUtc"
          ToUtcExclusive = textValue "query.toUtcExclusive"
          IncludePartial = includePartial }

    let chartGuideScope identity values =
        let query = queryDraft values
        identity, query.SourceId, query.Instrument, query.IntervalMinutes

    let fixedNumber (value: float) =
        string value

    let finiteNumber value =
        not (Double.IsNaN value || Double.IsInfinity value)

    let presentationTimestamp (metadata: TaTemporalPointPresentation) =
        metadata.EventTimeUtc |> Option.defaultValue metadata.IntervalStartUtc

    let parseCandleResolved temporal payload =
        payload
        |> Option.bind tryObject
        |> Option.bind (fun item ->
            match
                (temporal |> Option.map presentationTimestamp |> Option.orElseWith (fun () -> objectText "t" item)),
                objectNumber "o" item,
                objectNumber "h" item,
                objectNumber "l" item,
                objectNumber "c" item,
                objectNumber "v" item
            with
            | Some timestamp, Some openValue, Some high, Some low, Some close, Some volume
                when finiteNumber openValue
                     && finiteNumber high
                     && finiteNumber low
                     && finiteNumber close
                     && finiteNumber volume ->
                Some
                    { Timestamp = timestamp
                      Open = openValue
                      High = high
                      Low = low
                      Close = close
                      Volume = volume
                      Temporal = temporal }
            | _ -> None)

    let parseCandle value =
        let temporal, payload = pointPayload value
        parseCandleResolved temporal payload

    let parseLineResolved temporal payload =
        match payload, temporal with
        | Some(SduiValue.Number lineValue), Some metadata when finiteNumber lineValue ->
            Some { Timestamp = presentationTimestamp metadata; Value = lineValue; Temporal = temporal }
        | _ ->
            payload
            |> Option.bind tryObject
            |> Option.bind (fun item ->
                match temporal |> Option.map presentationTimestamp |> Option.orElseWith (fun () -> objectText "t" item), objectNumber "v" item with
                | Some timestamp, Some lineValue when finiteNumber lineValue ->
                    Some { Timestamp = timestamp; Value = lineValue; Temporal = temporal }
                | _ -> None)

    let parseLine value =
        let temporal, payload = pointPayload value
        parseLineResolved temporal payload

    let seriesValues dataRef data =
        resolvedSeries dataRef data
        |> Array.choose _.Payload

    let candleSeriesFromResolved resolved =
        resolved
        |> Array.choose (fun point -> parseCandleResolved point.Temporal point.Payload)

    let lineSeriesFromResolved resolved =
        resolved
        |> Array.choose (fun point -> parseLineResolved point.Temporal point.Payload)

    let candleSeries dataRef data =
        resolvedSeries dataRef data |> candleSeriesFromResolved

    let lineSeries dataRef data =
        resolvedSeries dataRef data |> lineSeriesFromResolved

    let candleSeriesPrepared dataRef prepared =
        resolvedSeriesPrepared dataRef prepared |> candleSeriesFromResolved

    let lineSeriesPrepared dataRef prepared =
        resolvedSeriesPrepared dataRef prepared |> lineSeriesFromResolved

    let linePointsByTimestamp (values: TaLinePoint array) =
        let lookup = Dictionary<string, TaLinePoint>()
        for point in values do
            lookup[point.Timestamp] <- point
        lookup

    let candlePointsByTimestamp (values: TaCandlePoint array) =
        let lookup = Dictionary<string, TaCandlePoint>()
        for point in values do
            lookup[point.Timestamp] <- point
        lookup

    let referenceSlotsByTimestamp (timestamps: string array) =
        let lookup = Dictionary<string, int>()
        for index in 0 .. timestamps.Length - 1 do
            if not (lookup.ContainsKey timestamps[index]) then
                lookup[timestamps[index]] <- index
        lookup

    let tryFindLinePoint key (lookup: Dictionary<string, TaLinePoint>) =
        match lookup.TryGetValue key with
        | true, value -> Some value
        | _ -> None

    let tryFindCandlePoint key (lookup: Dictionary<string, TaCandlePoint>) =
        match lookup.TryGetValue key with
        | true, value -> Some value
        | _ -> None

    let tryFindReferenceSlot key (lookup: Dictionary<string, int>) =
        match lookup.TryGetValue key with
        | true, value -> Some value
        | _ -> None

    let candleSeriesForTracePrepared (trace: TaTraceSpec) prepared =
        match trace.CandleDataRefs with
        | None -> candleSeriesPrepared trace.DataRef prepared
        | Some refs ->
            let valuesByTimestamp dataRef =
                lineSeriesPrepared dataRef prepared
                |> linePointsByTimestamp

            let opens = lineSeriesPrepared refs.OpenRef prepared
            let highs = valuesByTimestamp refs.HighRef
            let lows = valuesByTimestamp refs.LowRef
            let closes = valuesByTimestamp refs.CloseRef
            let volumes = valuesByTimestamp refs.VolumeRef

            opens
            |> Array.choose (fun openPoint ->
                match
                    tryFindLinePoint openPoint.Timestamp highs,
                    tryFindLinePoint openPoint.Timestamp lows,
                    tryFindLinePoint openPoint.Timestamp closes,
                    tryFindLinePoint openPoint.Timestamp volumes
                with
                | Some high, Some low, Some close, Some volume ->
                    Some
                        { Timestamp = openPoint.Timestamp
                          Open = openPoint.Value
                          High = high.Value
                          Low = low.Value
                          Close = close.Value
                          Volume = volume.Value
                          Temporal = openPoint.Temporal }
                | _ -> None)

    let sampleResolvedEvenly maximumCount (values: TaResolvedSeriesPoint array) =
        if maximumCount <= 0 || values.Length = 0 then
            [||]
        elif values.Length <= maximumCount then
            values
        elif maximumCount = 1 then
            [| values[values.Length - 1] |]
        else
            [| for sampleIndex in 0 .. maximumCount - 1 do
                   let sourceIndex =
                       int (Math.Round(float sampleIndex * float (values.Length - 1) / float (maximumCount - 1)))
                   yield values[sourceIndex] |]

    let candleSeriesForTracePreparedSampled maximumCount (trace: TaTraceSpec) prepared =
        match trace.CandleDataRefs with
        | None ->
            resolvedSeriesPrepared trace.DataRef prepared
            |> sampleResolvedEvenly maximumCount
            |> candleSeriesFromResolved
        | Some _ ->
            let values = candleSeriesForTracePrepared trace prepared
            if maximumCount <= 0 || values.Length = 0 then
                [||]
            elif values.Length <= maximumCount then
                values
            elif maximumCount = 1 then
                [| values[values.Length - 1] |]
            else
                [| for sampleIndex in 0 .. maximumCount - 1 do
                       let sourceIndex =
                           int (Math.Round(float sampleIndex * float (values.Length - 1) / float (maximumCount - 1)))
                       yield values[sourceIndex] |]

    let candleSeriesForTrace (trace: TaTraceSpec) data =
        candleSeriesForTracePrepared trace (prepareData data)

    let markerPlacementsPreparedWithIndexes
        (trace: TaTraceSpec)
        targetTraceId
        (targetByTimestamp: Dictionary<string, TaCandlePoint>)
        prepared
        (referenceSlots: Dictionary<string, int>)
        =
        prepared.RawData
        |> Map.tryFind trace.DataRef
        |> Option.bind tryTemporalSeries
        |> Option.bind (fun (axisRef, axisRevision, points) ->
            prepared.ResolvedAxes
            |> Map.tryFind axisRef
            |> Option.filter (fun axis -> axis.Revision = axisRevision)
            |> Option.map (fun axis ->
                points
                |> Array.collect (fun (position, payload) ->
                    match Map.tryFind position axis.Points, TaMarkerCodec.decodeBucket trace.DataRef payload with
                    | Some temporal, Ok markers ->
                        let timestamp = presentationTimestamp temporal
                        match
                            tryFindReferenceSlot timestamp referenceSlots,
                            tryFindCandlePoint timestamp targetByTimestamp
                        with
                        | Some slotIndex, Some targetPoint ->
                            markers
                            |> Array.map (fun marker ->
                                { TraceId = trace.TraceId
                                  TargetTraceId = targetTraceId
                                  Position = position
                                  SlotIndex = slotIndex
                                  Lane = 0
                                  Target = targetPoint
                                  Marker = marker })
                        | _ -> [||]
                    | _ -> [||])))
        |> Option.defaultValue [||]

    let markerPlacementsPrepared (trace: TaTraceSpec) (target: TaTraceSpec) prepared referenceTimestamps =
        let targetByTimestamp =
            candleSeriesForTracePrepared target prepared
            |> candlePointsByTimestamp
        let referenceSlots = referenceSlotsByTimestamp referenceTimestamps
        markerPlacementsPreparedWithIndexes trace target.TraceId targetByTimestamp prepared referenceSlots

    let assignAggregateMarkerLanes (placements: TaMarkerPlacement array) =
        let rec assign index counts assigned =
            if index >= placements.Length then
                assigned |> List.rev |> List.toArray
            else
                let placement = placements[index]
                let key = placement.TargetTraceId, placement.Position, placement.Marker.Anchor
                let lane = Map.tryFind key counts |> Option.defaultValue 0
                assign
                    (index + 1)
                    (Map.add key (lane + 1) counts)
                    ({ placement with Lane = lane } :: assigned)

        assign 0 Map.empty []

    [<Literal>]
    let DirectMarkerGlyphBudget = 4

    let markerPresentation (placements: TaMarkerPlacement array) =
        let groups =
            placements
            |> Array.groupBy (fun placement -> placement.TargetTraceId, placement.Position, placement.Marker.Anchor)

        let direct =
            groups
            |> Array.collect (fun (_, values) -> values |> Array.sortBy _.Lane |> Array.truncate DirectMarkerGlyphBudget)
            |> Array.sortBy (fun placement -> placement.SlotIndex, placement.Lane, placement.TraceId, placement.Marker.MarkerId)

        let overflow =
            groups
            |> Array.choose (fun ((targetTraceId, position, anchor), values) ->
                let ordered = values |> Array.sortBy _.Lane
                if ordered.Length <= DirectMarkerGlyphBudget then
                    None
                else
                    let hidden = ordered |> Array.skip DirectMarkerGlyphBudget
                    Some
                        { ClusterId = targetTraceId + ":" + string position + ":" + TaMarkerCodec.anchorText anchor
                          TargetTraceId = targetTraceId
                          Position = position
                          SlotIndex = ordered[0].SlotIndex
                          Anchor = anchor
                          Lane = DirectMarkerGlyphBudget
                          Markers = hidden })
            |> Array.sortBy (fun cluster -> cluster.SlotIndex, cluster.Lane, cluster.TargetTraceId)

        direct, overflow

    let overviewEventTimeSlot (timeline: string array) eventTime =
        if timeline.Length = 0 || String.IsNullOrWhiteSpace eventTime then
            None
        else
            let target = OverviewStripeValidation.normalizeUtcTimestamp eventTime
            let mutable low = 0
            let mutable high = timeline.Length
            while low < high do
                let middle = low + (high - low) / 2
                if compare timeline[middle] target <= 0 then low <- middle + 1
                else high <- middle
            let index = low - 1
            if index < 0 then None else Some(min (timeline.Length - 1) index)

    let overviewStripePlacementsPrepared (trace: TaTraceSpec) prepared referenceTimestamps =
        let normalizedReferenceTimestamps =
            referenceTimestamps
            |> Array.map OverviewStripeValidation.normalizeUtcTimestamp
        match TaOverviewStripeTraceOptionsCodec.tryDecode trace.Options with
        | None -> [||]
        | Some options ->
            prepared.RawData
            |> Map.tryFind trace.DataRef
            |> Option.bind tryTemporalSeries
            |> Option.bind (fun (axisRef, axisRevision, points) ->
                prepared.ResolvedAxes
                |> Map.tryFind axisRef
                |> Option.filter (fun axis -> axis.Revision = axisRevision)
                |> Option.map (fun axis ->
                    points
                    |> Array.collect (fun (position, payload) ->
                        match Map.tryFind position axis.Points, TaOverviewStripeCodec.decodeBucket trace.DataRef payload with
                        | Some temporal, Ok stripes ->
                            stripes
                            |> Array.choose (fun stripe ->
                                overviewEventTimeSlot normalizedReferenceTimestamps stripe.EventTimeUtc
                                |> Option.map (fun slotIndex ->
                                    { TraceId = trace.TraceId
                                      TargetTraceId = options.TargetTraceId
                                      CollisionGroup = options.CollisionGroup
                                      LayerOrder = options.LayerOrder
                                      Position = position
                                      SlotIndex = slotIndex
                                      Stripe = stripe }))
                        | _ -> [||])))
            |> Option.defaultValue [||]

    let overviewStripeVisuals (placements: TaOverviewStripePlacement array) =
        let collapsed =
            placements
            |> Array.groupBy (fun placement ->
                placement.TargetTraceId,
                placement.CollisionGroup,
                placement.SlotIndex,
                placement.TraceId,
                placement.LayerOrder)
            |> Array.map (fun ((targetTraceId, collisionGroup, slotIndex, traceId, layerOrder), values) ->
                targetTraceId, collisionGroup, slotIndex, traceId, layerOrder, values |> Array.map _.Stripe)

        collapsed
        |> Array.groupBy (fun (targetTraceId, collisionGroup, slotIndex, _, _, _) -> targetTraceId, collisionGroup, slotIndex)
        |> Array.collect (fun (_, values) ->
            values
            |> Array.sortBy (fun (_, _, _, traceId, layerOrder, _) -> layerOrder, traceId)
            |> Array.mapi (fun lane (targetTraceId, collisionGroup, slotIndex, traceId, layerOrder, stripes) ->
                { TraceId = traceId
                  TargetTraceId = targetTraceId
                  CollisionGroup = collisionGroup
                  LayerOrder = layerOrder
                  Lane = lane
                  SlotIndex = slotIndex
                  Stripes = stripes }))
        |> Array.sortBy (fun value -> value.SlotIndex, value.LayerOrder, value.TraceId)

    let markerTrianglePoints (shape: TaMarkerShape) (x: float) (y: float) (half: float) =
        match shape with
        | TaMarkerShape.TriangleUp ->
            Some [| x - half, y + half; x + half, y + half; x, y - half |]
        | TaMarkerShape.TriangleDown ->
            Some [| x - half, y - half; x + half, y - half; x, y + half |]
        | _ -> None

    let markerTooltipTextWith formatEventTime (placement: TaMarkerPlacement) =
        [| match placement.Marker.Label with
           | Some label when not (String.IsNullOrWhiteSpace label) -> yield label
           | _ -> ()
           yield "Event time: " + formatEventTime placement.Marker.EventTimeUtc
           for field in placement.Marker.Tooltip do
               yield field.Label + ": " + field.Value |]
        |> String.concat "\n"

    let markerTooltipText placement = markerTooltipTextWith id placement

    [<Literal>]
    let MarkerCursorItemBudget = 4

    let markerCursorItems slotIndex (placements: TaMarkerPlacement array) =
        placements
        |> Array.filter (fun placement -> placement.SlotIndex = slotIndex)
        |> Array.sortBy (fun placement -> placement.TraceId, placement.Lane, placement.Marker.MarkerId)
        |> Array.choose (fun placement ->
            placement.Marker.Label
            |> Option.map _.Trim()
            |> Option.filter (String.IsNullOrWhiteSpace >> not)
            |> Option.map (fun label ->
                { MarkerId = placement.Marker.MarkerId
                  EventTimeUtc = placement.Marker.EventTimeUtc
                  Category = placement.TraceId
                  SourceKind = "marker"
                  Label = label
                  Color = placement.Marker.Color
                  Tooltip = markerTooltipText placement }))

    let overviewStripeTooltipTextWith formatEventTime (category: string) (stripe: TaOverviewStripe) =
        [| match stripe.Label with
           | Some label when not (String.IsNullOrWhiteSpace label) -> yield label
           | _ -> yield category
           yield "Event time: " + formatEventTime stripe.EventTimeUtc
           for field in stripe.Tooltip do
               yield field.Label + ": " + field.Value |]
        |> String.concat "\n"

    let overviewStripeTooltipText category stripe = overviewStripeTooltipTextWith id category stripe

    let overviewStripeHoverTextWith formatEventTime (visuals: TaOverviewStripeVisual array) =
        visuals
        |> Array.collect (fun visual ->
            visual.Stripes
            |> Array.map (fun stripe ->
                let label = stripe.Label |> Option.defaultValue stripe.StripeId
                label + " · " + formatEventTime stripe.EventTimeUtc))
        |> Array.truncate 8
        |> String.concat " | "

    let cursorEventItemsWith formatEventTime slotIndex (traces: TaTraceSpec array) (markers: TaMarkerPlacement array) (stripes: TaOverviewStripePlacement array) =
        let traceOrder = traces |> Array.mapi (fun index trace -> trace.TraceId, index) |> Map.ofArray
        let traceCategory =
            traces
            |> Array.map (fun trace -> trace.TraceId, if String.IsNullOrWhiteSpace trace.Label then trace.TraceId else trace.Label.Trim())
            |> Map.ofArray
        let order traceId = Map.tryFind traceId traceOrder |> Option.defaultValue Int32.MaxValue
        let category traceId = Map.tryFind traceId traceCategory |> Option.defaultValue traceId
        let markerItems =
            markers
            |> Array.filter (fun placement -> placement.SlotIndex = slotIndex)
            |> Array.map (fun placement ->
                let categoryValue = category placement.TraceId
                let label =
                    placement.Marker.Label
                    |> Option.map _.Trim()
                    |> Option.filter (String.IsNullOrWhiteSpace >> not)
                    |> Option.defaultValue categoryValue
                placement.TraceId,
                (placement.Lane, placement.Marker.MarkerId),
                { MarkerId = placement.Marker.MarkerId
                  EventTimeUtc = placement.Marker.EventTimeUtc
                  Category = categoryValue
                  SourceKind = "marker"
                  Label = label
                  Color = placement.Marker.Color
                  Tooltip = markerTooltipTextWith formatEventTime placement })
        let markerEventIds =
            markerItems
            |> Array.map (fun (_, _, item) -> item.MarkerId)
            |> Set.ofArray
        let stripeItems =
            stripes
            |> Array.filter (fun placement ->
                placement.SlotIndex = slotIndex
                && not (Set.contains placement.Stripe.StripeId markerEventIds))
            |> Array.map (fun placement ->
                let categoryValue = category placement.TraceId
                let label =
                    placement.Stripe.Label
                    |> Option.map _.Trim()
                    |> Option.filter (String.IsNullOrWhiteSpace >> not)
                    |> Option.defaultValue categoryValue
                placement.TraceId,
                (placement.LayerOrder, placement.Stripe.StripeId),
                { MarkerId = placement.Stripe.StripeId
                  EventTimeUtc = placement.Stripe.EventTimeUtc
                  Category = categoryValue
                  SourceKind = "overview-stripe"
                  Label = label
                  Color = placement.Stripe.Color
                  Tooltip = overviewStripeTooltipTextWith formatEventTime categoryValue placement.Stripe })
        let byTrace =
            Array.append markerItems stripeItems
            |> Array.groupBy (fun (traceId, _, _) -> traceId)
            |> Array.sortBy (fst >> order)
            |> Array.map (fun (traceId, items) ->
                traceId,
                (items
                 |> Array.sortBy (fun (_, withinTraceOrder, item) -> withinTraceOrder, item.MarkerId)))
        let maximumItemsPerTrace =
            byTrace
            |> Array.map (snd >> Array.length)
            |> Array.append [| 0 |]
            |> Array.max
        [| for itemIndex in 0 .. maximumItemsPerTrace - 1 do
               for _, items in byTrace do
                   match Array.tryItem itemIndex items with
                   | Some(_, _, item) -> yield item
                   | None -> () |]

    let cursorEventItems slotIndex traces markers stripes =
        cursorEventItemsWith id slotIndex traces markers stripes

    let timestampParts (value: string) =
        if String.IsNullOrWhiteSpace value
           || value.Length < 19
           || value[4] <> '-'
           || value[7] <> '-'
           || (value[10] <> 'T' && value[10] <> ' ')
           || value[13] <> ':'
           || value[16] <> ':' then
            None
        else
            Some(value.Substring(0, 10), value.Substring(11, 8))

    let fullTimestamp value =
        timestampParts value
        |> Option.map (fun (date, time) -> date + " " + time)

    let effectiveTraces (row: TaRowSpec) =
        if not (isNull row.Traces) && row.Traces.Length > 0 then
            row.Traces
        else
            let kind =
                match row.Kind with
                | TaRowKind.Candlestick
                | TaRowKind.HeikinAshi -> TaTraceKind.Candlestick
                | TaRowKind.Volume -> TaTraceKind.Volume
                | _ -> TaTraceKind.Line

            [| { TraceId = row.RowId
                 Kind = kind
                 DataRef = row.DataRef
                 Label = row.RowId
                 Color = ""
                 Width = 1.25
                 Visible = true
                 CandleDataRefs = None
                 Options = Map.empty } |]

    let remainingPlotTraces (removed: Set<string * string>) (row: TaRowSpec) =
        effectiveTraces row
        |> Array.filter (fun trace ->
            trace.Visible && not (isOverlayTraceKind trace.Kind)
            && not (Set.contains (row.RowId, trace.TraceId) removed))

    let rowReferenceLength (row: TaRowSpec) data =
        effectiveTraces row
        |> Array.filter (fun trace -> trace.Visible && not (isOverlayTraceKind trace.Kind))
        |> Array.map (fun trace -> seriesValues trace.DataRef data |> Array.length)
        |> Array.sortDescending
        |> Array.tryHead
        |> Option.defaultValue 0

    let traceTimestamps (trace: TaTraceSpec) data =
        match trace.Kind with
        | TaTraceKind.Candlestick
        | TaTraceKind.Volume -> candleSeriesForTrace trace data |> Array.map _.Timestamp
        | TaTraceKind.Line
        | TaTraceKind.Histogram -> lineSeries trace.DataRef data |> Array.map _.Timestamp
        | TaTraceKind.Marker
        | TaTraceKind.OverviewStripe -> [||]

    let traceTimestampsPrepared (trace: TaTraceSpec) prepared =
        if isOverlayTraceKind trace.Kind then
            [||]
        else
            let dataRef =
                match trace.CandleDataRefs with
                | Some refs -> refs.OpenRef
                | None -> trace.DataRef
            let resolved = resolvedSeriesPrepared dataRef prepared
            let temporal =
                resolved
                |> Array.choose (fun point -> point.Temporal |> Option.map presentationTimestamp)
            if temporal.Length > 0 then
                temporal
            else
                match trace.Kind with
                | TaTraceKind.Candlestick
                | TaTraceKind.Volume -> candleSeriesForTracePrepared trace prepared |> Array.map _.Timestamp
                | TaTraceKind.Line
                | TaTraceKind.Histogram -> lineSeriesFromResolved resolved |> Array.map _.Timestamp
                | TaTraceKind.Marker
                | TaTraceKind.OverviewStripe -> [||]

    let traceTopologyTimestampsPrepared (trace: TaTraceSpec) prepared =
        if isOverlayTraceKind trace.Kind then
            [||]
        else
            let temporalPositions =
                resolvedSeriesPrepared trace.DataRef prepared
                |> Array.choose (fun point -> point.Temporal |> Option.map _.IntervalStartUtc)

            if temporalPositions.Length > 0 then temporalPositions
            else traceTimestampsPrepared trace prepared

    let referenceTimeline (rows: TaRowSpec array) data =
        let traces =
            rows
            |> Array.filter _.Visible
            |> Array.collect effectiveTraces
            |> Array.filter _.Visible

        traces
        |> Array.map (fun trace -> trace, traceTimestamps trace data |> Array.distinct)
        |> Array.filter (fun (_, timestamps) -> timestamps.Length > 0)
        |> Array.sortByDescending (fun (trace, timestamps) -> timestamps.Length, trace.Kind = TaTraceKind.Candlestick)
        |> Array.tryHead
        |> Option.map snd
        |> Option.defaultValue [||]

    let referenceTimelinePrepared (rows: TaRowSpec array) prepared =
        let traces =
            rows
            |> Array.filter _.Visible
            |> Array.collect effectiveTraces
            |> Array.filter _.Visible

        traces
        |> Array.map (fun trace -> trace, traceTimestampsPrepared trace prepared |> Array.distinct)
        |> Array.filter (fun (_, timestamps) -> timestamps.Length > 0)
        |> Array.sortByDescending (fun (trace, timestamps) -> timestamps.Length, trace.Kind = TaTraceKind.Candlestick)
        |> Array.tryHead
        |> Option.map snd
        |> Option.defaultValue [||]

    let rowTimeline (row: TaRowSpec) data =
        let traces = effectiveTraces row |> Array.filter _.Visible
        traces
        |> Array.tryFind (fun trace -> trace.DataRef = row.DataRef)
        |> Option.orElseWith (fun () -> traces |> Array.tryHead)
        |> Option.map (fun trace -> traceTimestamps trace data |> Array.distinct)
        |> Option.defaultValue [||]

    let rowTimelinePrepared (row: TaRowSpec) prepared =
        let traces = effectiveTraces row |> Array.filter _.Visible
        traces
        |> Array.tryFind (fun trace -> trace.DataRef = row.DataRef)
        |> Option.orElseWith (fun () -> traces |> Array.tryHead)
        |> Option.map (fun trace -> traceTimestampsPrepared trace prepared |> Array.distinct)
        |> Option.defaultValue [||]

    let referenceTimelineForDocument (document: TaWorkspaceDocument) data =
        match document.BaseRowId with
        | Some baseRowId ->
            document.Rows
            |> Array.tryFind (fun row -> row.Visible && row.RowId = baseRowId)
            |> Option.map (fun row -> rowTimeline row data)
            |> Option.defaultValue [||]
        | None -> referenceTimeline document.Rows data

    let referenceTimelineForDocumentPrepared (document: TaWorkspaceDocument) prepared =
        match document.BaseRowId with
        | Some baseRowId ->
            document.Rows
            |> Array.tryFind (fun row -> row.Visible && row.RowId = baseRowId)
            |> Option.map (fun row -> rowTimelinePrepared row prepared)
            |> Option.defaultValue [||]
        | None -> referenceTimelinePrepared document.Rows prepared

    let tradingDatesForRowTimelinePrepared (row: TaRowSpec) (timeline: string array) prepared =
        let dataRef =
            effectiveTraces row
            |> Array.filter _.Visible
            |> Array.tryFind (fun trace -> trace.DataRef = row.DataRef)
            |> Option.map (fun trace ->
                trace.CandleDataRefs |> Option.map _.OpenRef |> Option.defaultValue trace.DataRef)
            |> Option.defaultValue row.DataRef
        let dates =
            resolvedSeriesPrepared dataRef prepared
            |> Array.choose (fun point ->
                point.Payload |> Option.bind tryObject
                |> Option.bind (fun fields ->
                    let timestamp =
                        point.Temporal |> Option.map presentationTimestamp
                        |> Option.orElseWith (fun () -> objectText "t" fields)
                    match timestamp, objectNumber "tradingDate" fields with
                    | Some time, Some date when date >= 10000101.0 && date <= 99991231.0 && date = Math.Truncate date ->
                        Some(time, string (int date))
                    | _ -> None))
            |> Map.ofArray
        timeline |> Array.map (fun timestamp -> Map.tryFind timestamp dates)

    let referenceTradingDatesForDocumentPrepared (document: TaWorkspaceDocument) prepared =
        let timeline = referenceTimelineForDocumentPrepared document prepared
        let visibleRows = document.Rows |> Array.filter _.Visible
        let baseRow =
            document.BaseRowId
            |> Option.bind (fun rowId -> visibleRows |> Array.tryFind (fun row -> row.RowId = rowId))
            |> Option.orElseWith (fun () ->
                visibleRows |> Array.sortByDescending (fun row -> rowTimelinePrepared row prepared |> Array.length) |> Array.tryHead)
        baseRow
        |> Option.map (fun row -> tradingDatesForRowTimelinePrepared row timeline prepared)
        |> Option.defaultWith (fun () -> Array.create timeline.Length None)

    let traceReferencePoints (trace: TaTraceSpec) data =
        match trace.Kind with
        | TaTraceKind.Candlestick
        | TaTraceKind.Volume ->
            candleSeriesForTrace trace data
            |> Array.map (fun point -> point.Timestamp, point.Temporal)
        | TaTraceKind.Line
        | TaTraceKind.Histogram ->
            lineSeries trace.DataRef data
            |> Array.map (fun point -> point.Timestamp, point.Temporal)
        | TaTraceKind.Marker
        | TaTraceKind.OverviewStripe -> [||]
        |> Array.distinctBy fst

    let rowReferencePoints (row: TaRowSpec) data =
        let traces = effectiveTraces row |> Array.filter _.Visible
        traces
        |> Array.tryFind (fun trace -> trace.DataRef = row.DataRef)
        |> Option.orElseWith (fun () -> traces |> Array.tryHead)
        |> Option.map (fun trace -> traceReferencePoints trace data)
        |> Option.defaultValue [||]

    let referencePointsForDocument (document: TaWorkspaceDocument) data =
        match document.BaseRowId with
        | Some baseRowId ->
            document.Rows
            |> Array.tryFind (fun row -> row.Visible && row.RowId = baseRowId)
            |> Option.map (fun row -> rowReferencePoints row data)
            |> Option.defaultValue [||]
        | None ->
            document.Rows
            |> Array.filter _.Visible
            |> Array.collect effectiveTraces
            |> Array.filter _.Visible
            |> Array.map (fun trace -> trace, traceReferencePoints trace data)
            |> Array.filter (fun (_, points) -> points.Length > 0)
            |> Array.sortByDescending (fun (trace, points) -> points.Length, trace.Kind = TaTraceKind.Candlestick)
            |> Array.tryHead
            |> Option.map snd
            |> Option.defaultValue [||]

    let tryUtcTimestamp (value: string) =
        let trimmed = if isNull value then "" else value.Trim()
        let candidate =
            if trimmed.Length = 10 && trimmed[4] = '-' && trimmed[7] = '-' then
                trimmed + "T00:00:00Z"
            else
                trimmed
        let suffixStart =
            if candidate.EndsWith("Z") then candidate.Length - 1
            elif candidate.EndsWith("+00:00") then candidate.Length - 6
            else -1
        let fixedShape =
            suffixStart >= 19
            && candidate.Length >= 20
            && candidate[4] = '-'
            && candidate[7] = '-'
            && (candidate[10] = 'T' || candidate[10] = 't')
            && candidate[13] = ':'
            && candidate[16] = ':'
        let digitIndexes = [| 0; 1; 2; 3; 5; 6; 8; 9; 11; 12; 14; 15; 17; 18 |]
        let digitsValid =
            fixedShape
            && digitIndexes
               |> Array.forall (fun index ->
                   let character = candidate[index]
                   character >= '0' && character <= '9')
        let fraction =
            if suffixStart = 19 then Some ""
            elif suffixStart > 20 && candidate[19] = '.' then Some(candidate.Substring(20, suffixStart - 20))
            else None
        let fractionValid =
            fraction
            |> Option.exists (fun digits ->
                digits.Length <= 7
                && digits
                   |> Seq.forall (fun character -> character >= '0' && character <= '9'))

        if not digitsValid || not fractionValid then
            None
        else
            let number start count = Int32.Parse(candidate.Substring(start, count))
            let month = number 5 2
            let day = number 8 2
            let hour = number 11 2
            let minute = number 14 2
            let second = number 17 2
            let year = number 0 4
            let leapYear = year % 400 = 0 || (year % 4 = 0 && year % 100 <> 0)
            let daysInMonth =
                match month with
                | 2 -> if leapYear then 29 else 28
                | 4 | 6 | 9 | 11 -> 30
                | 1 | 3 | 5 | 7 | 8 | 10 | 12 -> 31
                | _ -> 0
            if day < 1 || day > daysInMonth || hour > 23 || minute > 59 || second > 59 then
                None
            else
                let normalizedFraction = ((fraction |> Option.defaultValue "") + "0000000").Substring(0, 7)
                Some(candidate.Substring(0, 10) + "T" + candidate.Substring(11, 8) + "." + normalizedFraction)

    let referenceTradingDatesForTimelinePrepared document (timeline: string array) prepared =
        let datesByTime =
            Array.zip
                (referenceTimelineForDocumentPrepared document prepared)
                (referenceTradingDatesForDocumentPrepared document prepared)
            |> Array.choose (fun (timestamp, date) ->
                match tryUtcTimestamp timestamp, date with
                | Some key, Some tradingDate -> Some(key, tradingDate)
                | _ -> None)
            |> Map.ofArray
        timeline |> Array.map (tryUtcTimestamp >> Option.bind (fun key -> Map.tryFind key datesByTime))

    let mainTradingDatesForTimelinePrepared (document: TaWorkspaceDocument option) row timeline prepared =
        match document with
        | Some shared when shared.SharedTimeAxis -> referenceTradingDatesForTimelinePrepared shared timeline prepared
        | _ -> tradingDatesForRowTimelinePrepared row timeline prepared

    let queryViewportSelection latestGeneration intentGeneration (query: TaQueryChange) (document: TaWorkspaceDocument) data =
        if intentGeneration <> latestGeneration then
            TaQueryViewportSelection.Stale
        else
            match query.FromUtc, query.ToUtcExclusive with
            | None, None -> TaQueryViewportSelection.NotRequested
            | Some fromText, Some toText ->
                match tryUtcTimestamp fromText, tryUtcTimestamp toText with
                | Some fromUtc, Some toUtc when fromUtc < toUtc ->
                    let parsedPoints =
                        referencePointsForDocument document data
                        |> Array.map (fun (timestamp, temporal) ->
                            match temporal with
                            | Some metadata ->
                                match tryUtcTimestamp metadata.IntervalStartUtc, tryUtcTimestamp metadata.IntervalEndUtc with
                                | Some startUtc, Some endUtc when startUtc < endUtc -> Some(startUtc, endUtc, true)
                                | _ -> None
                            | None ->
                                tryUtcTimestamp timestamp
                                |> Option.map (fun instant -> instant, instant, false))

                    if parsedPoints |> Array.exists Option.isNone then
                        TaQueryViewportSelection.Invalid "query-axis-invalid: one or more reference timestamps are not valid UTC values."
                    else
                        let points = parsedPoints |> Array.choose id
                        let mutable low = 0
                        let mutable high = points.Length
                        while low < high do
                            let middle = low + (high - low) / 2
                            let startUtc, endUtc, hasInterval = points[middle]
                            let startsAfterFrom = if hasInterval then endUtc > fromUtc else startUtc >= fromUtc
                            if startsAfterFrom then high <- middle else low <- middle + 1
                        let first = low

                        low <- 0
                        high <- points.Length
                        while low < high do
                            let middle = low + (high - low) / 2
                            let startUtc, _, _ = points[middle]
                            if startUtc >= toUtc then high <- middle else low <- middle + 1
                        let lastExclusive = low

                        if first >= lastExclusive then
                            TaQueryViewportSelection.NoIntersection
                        else
                            TaQueryViewportSelection.Selected
                                { StartIndex = first
                                  Count = lastExclusive - first }
                | Some _, Some _ ->
                    TaQueryViewportSelection.Invalid "query-range-invalid: FromUtc must be earlier than ToUtcExclusive."
                | _ ->
                    TaQueryViewportSelection.Invalid "query-range-invalid: FromUtc and ToUtcExclusive must be valid UTC timestamps."
            | _ ->
                TaQueryViewportSelection.Invalid "query-range-invalid: FromUtc and ToUtcExclusive must be supplied together."

    let acceptedQueryViewportSettlement
        latestGeneration
        intentGeneration
        baselineDataRevision
        baselineQueryGeneration
        currentDataRevision
        currentQueryGeneration
        query
        document
        data =
        if intentGeneration <> latestGeneration then
            TaAcceptedQueryViewportSettlement.Settled TaQueryViewportSelection.Stale
        elif currentDataRevision <= baselineDataRevision then
            TaAcceptedQueryViewportSettlement.AwaitAuthoritativeFrame
        else
            let selection = queryViewportSelection latestGeneration intentGeneration query document data
            // Loaded-coverage QueryGeneration belongs to coverage-window settlement and does not
            // necessarily advance for ChangeTaQuery. A selected range in a newer data revision is
            // positive materialization evidence; a generation-stable NoIntersection is not final.
            match selection with
            | TaQueryViewportSelection.NoIntersection when currentQueryGeneration <= baselineQueryGeneration ->
                TaAcceptedQueryViewportSettlement.AwaitAuthoritativeFrame
            | _ -> TaAcceptedQueryViewportSettlement.Settled selection

    let tryBaseRow (document: TaWorkspaceDocument) : (string * TaRowSpec) option =
        document.BaseRowId
        |> Option.bind (fun baseRowId ->
            document.Rows
            |> Array.tryFind (fun row -> row.Visible && row.RowId = baseRowId)
            |> Option.map (fun row -> baseRowId, row))

    let tryBasePointIntervalEnd row data timestamp =
        effectiveTraces row
        |> Array.filter _.Visible
        |> Array.tryFind (fun trace -> trace.DataRef = row.DataRef)
        |> Option.bind (fun trace ->
            match trace.Kind with
            | TaTraceKind.Candlestick
            | TaTraceKind.Volume ->
                candleSeriesForTrace trace data
                |> Array.tryFind (fun point -> point.Timestamp = timestamp)
                |> Option.bind _.Temporal
                |> Option.map _.IntervalEndUtc
            | TaTraceKind.Line
            | TaTraceKind.Histogram ->
                lineSeries trace.DataRef data
                |> Array.tryFind (fun point -> point.Timestamp = timestamp)
                |> Option.bind _.Temporal
                |> Option.map _.IntervalEndUtc
            | TaTraceKind.Marker
            | TaTraceKind.OverviewStripe -> None)

    let tryBasePointIntervalEndPrepared row prepared timestamp =
        effectiveTraces row
        |> Array.filter _.Visible
        |> Array.tryFind (fun trace -> trace.DataRef = row.DataRef)
        |> Option.bind (fun trace ->
            let dataRef =
                match trace.CandleDataRefs with
                | Some refs -> refs.OpenRef
                | None -> trace.DataRef
            resolvedSeriesPrepared dataRef prepared
            |> Array.tryPick (fun point ->
                point.Temporal
                |> Option.filter (fun temporal -> presentationTimestamp temporal = timestamp)
                |> Option.map _.IntervalEndUtc))

    let timestampInInterval timestamp (metadata: TaTemporalPointPresentation) =
        compare timestamp metadata.IntervalStartUtc >= 0
        && compare timestamp metadata.IntervalEndUtc < 0

    let availableAtOrAfter timestamp (metadata: TaTemporalPointPresentation) =
        metadata.AvailableAtUtc
        |> Option.exists (fun availableAt -> compare availableAt timestamp <= 0)

    let pointMatchesTimestamp timestamp pointTimestamp temporal =
        match temporal with
        | Some metadata when metadata.Projection = "repeat-across-base-buckets" || metadata.Projection = "candle-span" ->
            timestampInInterval timestamp metadata
        | Some metadata when metadata.Projection = "step-after-close" ->
            availableAtOrAfter timestamp metadata
        | _ -> pointTimestamp = timestamp

    let tryCandleAt timestamp (values: TaCandlePoint array) =
        values
        |> Array.filter (fun value -> pointMatchesTimestamp timestamp value.Timestamp value.Temporal)
        |> Array.tryLast

    let tryLineAt timestamp (values: TaLinePoint array) =
        values
        |> Array.filter (fun value -> pointMatchesTimestamp timestamp value.Timestamp value.Temporal)
        |> Array.tryLast

    let finalizedTemporal (metadata: TaTemporalPointPresentation) =
        metadata.Finality.Trim().ToLower() = "final"

    let finalizedCursorMatch timestamp pointTimestamp temporal =
        match temporal with
        | None -> pointTimestamp = timestamp
        | Some metadata when not (finalizedTemporal metadata) -> false
        | Some metadata when metadata.Projection = "repeat-across-base-buckets" || metadata.Projection = "candle-span" ->
            timestampInInterval timestamp metadata
        | Some metadata when metadata.Projection = "step-after-close" ->
            availableAtOrAfter timestamp metadata
        | Some _ -> pointTimestamp = timestamp

    let finalizedAsOf timestamp temporal =
        temporal
        |> Option.exists (fun metadata -> finalizedTemporal metadata && availableAtOrAfter timestamp metadata)

    let tryCandleForCursor isBaseRow timestamp (values: TaCandlePoint array) =
        if isBaseRow then tryCandleAt timestamp values
        else
            values
            |> Array.tryFindBack (fun value -> finalizedCursorMatch timestamp value.Timestamp value.Temporal)
            |> Option.orElseWith (fun () ->
                values
                |> Array.tryFindBack (fun value -> finalizedAsOf timestamp value.Temporal))

    let tryLineForCursor isBaseRow timestamp (values: TaLinePoint array) =
        if isBaseRow then tryLineAt timestamp values
        else
            values
            |> Array.tryFindBack (fun value -> finalizedCursorMatch timestamp value.Timestamp value.Temporal)
            |> Option.orElseWith (fun () ->
                values
                |> Array.tryFindBack (fun value -> finalizedAsOf timestamp value.Temporal))

    let candleCursorPointValue label kind (point: TaCandlePoint) =
        let baseValue =
            if kind = TaTraceKind.Volume then fixedNumber point.Volume
            else
                "O " + fixedNumber point.Open
                + " H " + fixedNumber point.High
                + " L " + fixedNumber point.Low
                + " C " + fixedNumber point.Close
        let value =
            match point.Temporal with
            | Some metadata -> baseValue + " | " + metadata.ScaleKey + " " + metadata.Finality + " | " + metadata.SourceIntervalId
            | None -> baseValue
        { Label = label; Value = value }

    let candleCursorValue label kind isBaseRow timestamp values =
        tryCandleForCursor isBaseRow timestamp values
        |> Option.map (candleCursorPointValue label kind)

    let lineCursorPointValue label (point: TaLinePoint) =
        let value =
            match point.Temporal with
            | Some metadata -> fixedNumber point.Value + " | " + metadata.ScaleKey + " " + metadata.Finality + " | " + metadata.SourceIntervalId
            | None -> fixedNumber point.Value
        { Label = label; Value = value }

    let lineCursorValue label isBaseRow timestamp values =
        tryLineForCursor isBaseRow timestamp values
        |> Option.map (lineCursorPointValue label)

    let lowerTimestampBound (referenceTimestamps: string array) value =
        let mutable low = 0
        let mutable high = referenceTimestamps.Length
        while low < high do
            let middle = low + (high - low) / 2
            if compare referenceTimestamps[middle] value < 0 then low <- middle + 1
            else high <- middle
        low

    let upperTimestampBound (referenceTimestamps: string array) value =
        let mutable low = 0
        let mutable high = referenceTimestamps.Length
        while low < high do
            let middle = low + (high - low) / 2
            if compare referenceTimestamps[middle] value <= 0 then low <- middle + 1
            else high <- middle
        low

    let matchingReferenceRange (referenceTimestamps: string array) pointTimestamp temporal =
        let first, lastExclusive =
            match temporal with
            | Some metadata when metadata.Projection = "repeat-across-base-buckets" || metadata.Projection = "candle-span" ->
                lowerTimestampBound referenceTimestamps metadata.IntervalStartUtc,
                lowerTimestampBound referenceTimestamps metadata.IntervalEndUtc
            | Some metadata when metadata.Projection = "step-after-close" ->
                match metadata.AvailableAtUtc with
                | Some availableAt -> lowerTimestampBound referenceTimestamps availableAt, referenceTimestamps.Length
                | None -> 0, 0
            | _ ->
                lowerTimestampBound referenceTimestamps pointTimestamp,
                upperTimestampBound referenceTimestamps pointTimestamp

        if first >= lastExclusive then None
        else Some(first, lastExclusive)

    let matchingReferenceIndexes (referenceTimestamps: string array) pointTimestamp temporal =
        match matchingReferenceRange referenceTimestamps pointTimestamp temporal with
        | Some(first, lastExclusive) -> [| first .. lastExclusive - 1 |]
        | None -> [||]

    let projectedSourceTimestampsWhere includePoint (referenceTimestamps: string array) dataRef prepared =
        let projected: string option array = Array.create referenceTimestamps.Length None
        resolvedSeriesPrepared dataRef prepared
        |> Array.iteri (fun sourceIndex point ->
            if includePoint point then
                let sourceTimestamp = point.Temporal |> Option.map presentationTimestamp
                let range =
                    match sourceTimestamp, point.Temporal with
                    | Some timestamp, temporal -> matchingReferenceRange referenceTimestamps timestamp temporal
                    | None, _ when sourceIndex < referenceTimestamps.Length -> Some(sourceIndex, sourceIndex + 1)
                    | _ -> None

                match range with
                | Some(first, lastExclusive) ->
                    let timestamp = sourceTimestamp |> Option.defaultValue referenceTimestamps[first]
                    for index in first .. lastExclusive - 1 do
                        projected[index] <- Some timestamp
                | None -> ())
        projected

    let projectedSourceTimestamps referenceTimestamps dataRef prepared =
        projectedSourceTimestampsWhere (fun _ -> true) referenceTimestamps dataRef prepared

    let projectedLastSourceTimestampWhere includePoint (referenceTimestamps: string array) dataRef prepared =
        let projected: string option array = Array.create referenceTimestamps.Length None
        resolvedSeriesPrepared dataRef prepared
        |> Array.tryLast
        |> Option.filter includePoint
        |> Option.iter (fun point ->
            let sourceTimestamp = point.Temporal |> Option.map presentationTimestamp
            let range =
                match sourceTimestamp, point.Temporal with
                | Some timestamp, temporal -> matchingReferenceRange referenceTimestamps timestamp temporal
                | None, _ when referenceTimestamps.Length > 0 -> Some(referenceTimestamps.Length - 1, referenceTimestamps.Length)
                | _ -> None

            match range with
            | Some(first, lastExclusive) ->
                let timestamp = sourceTimestamp |> Option.defaultValue referenceTimestamps[first]
                for index in first .. lastExclusive - 1 do
                    projected[index] <- Some timestamp
            | None -> ())
        projected

    let projectedLinePoints (referenceTimestamps: string array) (points: TaLinePoint array) =
        let projected: TaLinePoint option array = Array.create referenceTimestamps.Length None
        let nextUnassignedSlot = Array.init (referenceTimestamps.Length + 1) id

        let rec findNextUnassigned index =
            let parent = nextUnassignedSlot[index]
            if parent = index then index
            else
                let root = findNextUnassigned parent
                nextUnassignedSlot[index] <- root
                root

        // Reverse assignment preserves the prior "last matching source point wins" rule,
        // while path compression ensures every reference slot is materialized at most once.
        let mutable sourceIndex = points.Length - 1
        while sourceIndex >= 0 do
            let point = points[sourceIndex]
            match matchingReferenceRange referenceTimestamps point.Timestamp point.Temporal with
            | Some(first, lastExclusive) ->
                let mutable targetIndex = findNextUnassigned first
                while targetIndex < lastExclusive do
                    projected[targetIndex] <- Some point
                    nextUnassignedSlot[targetIndex] <- findNextUnassigned (targetIndex + 1)
                    targetIndex <- nextUnassignedSlot[targetIndex]
            | None -> ()
            sourceIndex <- sourceIndex - 1

        projected
        |> Array.mapi (fun index point -> point |> Option.map (fun value -> index, value))
        |> Array.choose id

    let compactProjectedLinePoints maximumVisualPoints referenceLength (values: (int * TaLinePoint) array) =
        if referenceLength <= maximumVisualPoints || values.Length <= maximumVisualPoints then
            values
        else
            let bucketCount = max 1 (maximumVisualPoints / 2)
            let occupied = Array.create bucketCount false
            let minimumSlots = Array.zeroCreate<int> bucketCount
            let minimumPoints = Array.zeroCreate<TaLinePoint> bucketCount
            let maximumSlots = Array.zeroCreate<int> bucketCount
            let maximumPoints = Array.zeroCreate<TaLinePoint> bucketCount

            for slotIndex, point in values do
                let bucketIndex = min (bucketCount - 1) (slotIndex * bucketCount / referenceLength)
                if not occupied[bucketIndex] then
                    occupied[bucketIndex] <- true
                    minimumSlots[bucketIndex] <- slotIndex
                    minimumPoints[bucketIndex] <- point
                    maximumSlots[bucketIndex] <- slotIndex
                    maximumPoints[bucketIndex] <- point
                else
                    if point.Value < minimumPoints[bucketIndex].Value then
                        minimumSlots[bucketIndex] <- slotIndex
                        minimumPoints[bucketIndex] <- point
                    if point.Value > maximumPoints[bucketIndex].Value then
                        maximumSlots[bucketIndex] <- slotIndex
                        maximumPoints[bucketIndex] <- point

            let compacted = ResizeArray<int * TaLinePoint>(maximumVisualPoints)
            for bucketIndex in 0 .. bucketCount - 1 do
                if occupied[bucketIndex] then
                    let minimum = minimumSlots[bucketIndex], minimumPoints[bucketIndex]
                    let maximum = maximumSlots[bucketIndex], maximumPoints[bucketIndex]
                    if fst minimum = fst maximum then
                        compacted.Add minimum
                    elif fst minimum < fst maximum then
                        compacted.Add minimum
                        compacted.Add maximum
                    else
                        compacted.Add maximum
                        compacted.Add minimum

            compacted.ToArray()

    let candleSlotRange (referenceTimestamps: string array) (point: TaCandlePoint) =
        matchingReferenceRange referenceTimestamps point.Timestamp point.Temporal

    let candleSpanInVisibleWindow (fullTimeline: string array) (visibleTimeline: string array) (point: TaCandlePoint) =
        if visibleTimeline.Length = 0 then None
        else
            let offset = lowerTimestampBound fullTimeline visibleTimeline[0]
            if offset >= fullTimeline.Length || fullTimeline[offset] <> visibleTimeline[0] then None
            else
                candleSlotRange fullTimeline point
                |> Option.bind (fun (first, lastExclusive) ->
                    let firstVisible, lastVisible = first - offset, lastExclusive - offset
                    if lastVisible <= 0 || firstVisible >= visibleTimeline.Length then None
                    else Some(firstVisible, lastVisible))

    let projectedCandleSlots (referenceTimestamps: string array) (point: TaCandlePoint) =
        let matchingSlots = matchingReferenceIndexes referenceTimestamps point.Timestamp point.Temporal
        let sourceSpanCount = matchingSlots.Length
        matchingSlots |> Array.map (fun slotIndex -> slotIndex, sourceSpanCount, point)

    let projectRanges referenceCount (values: 'T array) rangeForValue =
        let projected: 'T option array = Array.create referenceCount None
        let nextUnassignedSlot = Array.init (referenceCount + 1) id

        let rec findNextUnassigned index =
            let parent = nextUnassignedSlot[index]
            if parent = index then index
            else
                let root = findNextUnassigned parent
                nextUnassignedSlot[index] <- root
                root

        let mutable sourceIndex = values.Length - 1
        while sourceIndex >= 0 do
            let value = values[sourceIndex]
            match rangeForValue value with
            | Some(first, lastExclusive) when first < lastExclusive ->
                let mutable targetIndex = findNextUnassigned first
                while targetIndex < lastExclusive do
                    projected[targetIndex] <- Some value
                    nextUnassignedSlot[targetIndex] <- findNextUnassigned (targetIndex + 1)
                    targetIndex <- nextUnassignedSlot[targetIndex]
            | _ -> ()
            sourceIndex <- sourceIndex - 1

        projected

    let projectedCandleCursorValues isBaseRow (referenceTimestamps: string array) (values: TaCandlePoint array) =
        if isBaseRow then
            projectRanges
                referenceTimestamps.Length
                values
                (fun value -> matchingReferenceRange referenceTimestamps value.Timestamp value.Temporal)
        else
            let primary =
                projectRanges
                    referenceTimestamps.Length
                    values
                    (fun value ->
                        match value.Temporal with
                        | Some metadata when finalizedTemporal metadata ->
                            matchingReferenceRange referenceTimestamps value.Timestamp value.Temporal
                        | _ -> None)

            let fallback =
                projectRanges
                    referenceTimestamps.Length
                    values
                    (fun value ->
                        match value.Temporal with
                        | Some metadata when finalizedTemporal metadata ->
                            metadata.AvailableAtUtc
                            |> Option.bind (fun availableAt ->
                                let first = lowerTimestampBound referenceTimestamps availableAt
                                if first < referenceTimestamps.Length then Some(first, referenceTimestamps.Length)
                                else None)
                        | _ -> None)

            Array.map2 (fun direct prior -> direct |> Option.orElse prior) primary fallback

    let temporalDetailWith formatEventTime (metadata: TaTemporalPointPresentation) =
        let availability = metadata.AvailableAtUtc |> Option.map formatEventTime |> Option.defaultValue "unknown"
        let quality = metadata.Quality |> Option.defaultValue "unknown"
        $"{metadata.ScaleKey} | {metadata.Finality} | quality {quality} | frontier {formatEventTime metadata.ObservedThroughUtc} | available {availability}"

    let temporalDetail metadata = temporalDetailWith id metadata

    let latestTemporalMetadata (trace: TaTraceSpec) data =
        resolvedSeries trace.DataRef data
        |> Array.choose _.Temporal
        |> Array.tryLast

    let latestTemporalMetadataPrepared (trace: TaTraceSpec) prepared =
        resolvedSeriesPrepared trace.DataRef prepared
        |> Array.choose _.Temporal
        |> Array.tryLast

    let rowTemporalMetadata (row: TaRowSpec) data =
        effectiveTraces row
        |> Array.filter (fun trace -> trace.Visible && not (isOverlayTraceKind trace.Kind))
        |> Array.choose (fun trace -> latestTemporalMetadata trace data)
        |> Array.distinctBy (fun value -> value.ScaleKey, value.Finality, value.ObservedThroughUtc, value.Quality)

    let rowTemporalMetadataPrepared (row: TaRowSpec) prepared =
        effectiveTraces row
        |> Array.filter (fun trace -> trace.Visible && not (isOverlayTraceKind trace.Kind))
        |> Array.choose (fun trace -> latestTemporalMetadataPrepared trace prepared)
        |> Array.distinctBy (fun value -> value.ScaleKey, value.Finality, value.ObservedThroughUtc, value.Quality)

    let clampWindow minimumCount maximumCount total requested =
        if total <= 0 then
            { StartIndex = 0; Count = 0 }
        else
            let upper = min maximumCount total
            let lower = min minimumCount upper
            let count = max lower (min requested.Count upper)
            let startIndex = max 0 (min requested.StartIndex (total - count))
            { StartIndex = startIndex; Count = count }

    let resolveWindow minimumCount maximumCount total followLatest requested =
        let bounded = clampWindow minimumCount maximumCount total requested

        if followLatest && bounded.Count > 0 then
            { bounded with StartIndex = max 0 (total - bounded.Count) }
        else
            bounded

    let tryCoverageActiveLocalWindow total (projection: TaLoadedCoverageProjection) =
        let active = projection.ActiveDetail
        // Coverage segment ordinals belong to the active bar axis. GLOBAL may
        // instead use the 1K authority and cannot provide a 930K/60K local index.
        let residentStart =
            match projection.Segments with
            | [|segment|] when segment.ObservationCount=int64 total -> Some segment.StartObservationOrdinal
            | _ ->
                match projection.GlobalOverview with
                | Some overview when overview.AxisRef=active.BaseAxisRef && overview.ResidentObservationCount=total ->
                    Some overview.ResidentStartObservationOrdinal
                | _ when active.ObservationCount=total -> Some active.StartObservationOrdinal
                | _ -> None
        residentStart |> Option.bind (fun first ->
            let offset = active.StartObservationOrdinal-first
            if total<=0 || active.ObservationCount<=0 || offset<0L || offset+int64 active.ObservationCount>int64 total then None
            else Some {StartIndex=int offset;Count=active.ObservationCount})

    let viewportScopeKey canvasKey coverageIdentity (defaultView: Map<string, SduiValue>) =
        let authority = canvasKey + "|" + (coverageIdentity |> Option.defaultValue "legacy")
        // A host focus can select another window without changing its market
        // authority. Ordinary data/query revisions keep this explicit id.
        match Map.tryFind "viewportCommitId" defaultView with
        | Some(SduiValue.Text commitId) when not(String.IsNullOrWhiteSpace commitId) ->
            authority + "|viewport:" + commitId
        | _ -> authority

    let initialViewportWindow minimumCount fallbackCount maximumCount total (defaultView: Map<string, SduiValue>) =
        let requestedCount =
            match Map.tryFind "visibleBars" defaultView with
            | Some(SduiValue.Number value)
                when not (Double.IsNaN value || Double.IsInfinity value)
                     && value >= 1.0
                     && value <= float Int32.MaxValue
                     && Math.Floor value = value ->
                int value
            | _ -> fallbackCount

        resolveWindow
            minimumCount
            maximumCount
            total
            true
            { StartIndex = 0
              Count = requestedCount }

    let initialViewportWindowForCoverage minimumCount fallbackCount maximumCount total defaultView projection =
        let selected = projection |> Option.bind (tryCoverageActiveLocalWindow total)
        match selected with
        | Some window ->
            let count = min maximumCount window.Count
            {StartIndex=window.StartIndex+window.Count-count;Count=count}
        | None -> initialViewportWindow minimumCount fallbackCount maximumCount total defaultView

    let tryBootstrapCoverageExpansionWindow
        minimumCount
        maximumCount
        previousReferenceLength
        currentReferenceLength
        followLatest
        currentWindow
        (previous: TaLoadedCoverageProjection)
        (current: TaLoadedCoverageProjection) =
        let previousActiveCount =
            max 0 (min previousReferenceLength previous.ActiveDetail.ObservationCount)
        let previousActiveWindow =
            resolveWindow
                minimumCount
                maximumCount
                previousReferenceLength
                true
                { StartIndex = 0
                  Count = previousActiveCount }
        let currentActiveCount =
            max 0 (min currentReferenceLength current.ActiveDetail.ObservationCount)
        let currentWindowCount = min maximumCount currentActiveCount
        let currentActiveStart =
            match tryCoverageActiveLocalWindow currentReferenceLength current with
            | Some window -> Some window.StartIndex
            | None ->
                match current.GlobalOverview with
                | Some overview when overview.AxisRef = current.ActiveDetail.BaseAxisRef ->
                    let offset = current.ActiveDetail.StartObservationOrdinal - overview.ResidentStartObservationOrdinal
                    if offset < 0L || offset > int64 Int32.MaxValue then None else Some(int offset)
                | _ -> Some(max 0 (currentReferenceLength - currentActiveCount))

        if
            not followLatest
            || previous.CoverageIdentity <> current.CoverageIdentity
            || previous.QueryGeneration <> current.QueryGeneration
            || current.CoverageRevision <= previous.CoverageRevision
            || currentActiveCount <= previousActiveCount
            || currentWindow <> previousActiveWindow
            || currentWindowCount <= 0
        then
            None
        else
            currentActiveStart
            |> Option.bind (fun activeStart ->
                let activeEnd = activeStart + currentActiveCount
                if activeStart < 0 || activeEnd > currentReferenceLength then
                    None
                else
                    Some
                        (clampWindow
                            minimumCount
                            maximumCount
                            currentReferenceLength
                            { StartIndex = activeEnd - currentWindowCount
                              Count = currentWindowCount }))

    let viewportMaximumStart total window =
        max 0 (total - max 0 window.Count)

    let previewWindow total window candidateStart =
        { window with
            StartIndex = max 0 (min candidateStart (viewportMaximumStart total window)) }

    let commitPreview total window candidateStart =
        let next = previewWindow total window candidateStart
        next.StartIndex = viewportMaximumStart total next, next

    let releaseNavigatorDraft committed (_preferPendingBoundary: bool) renderedDraft publishedDraft pendingDraft =
        pendingDraft
        |> Option.orElse renderedDraft
        |> Option.orElse publishedDraft
        |> Option.defaultValue committed

    let navigatorGestureBaseline committed renderedDraft publishedDraft =
        renderedDraft
        |> Option.orElse publishedDraft
        |> Option.defaultValue committed

    let previewWindowBounds minimumCount maximumCount total committed drag delta =
        let committed = clampWindow minimumCount maximumCount total committed

        if committed.Count <= 0 then
            committed
        else
            let startIndex = committed.StartIndex
            let endExclusive = startIndex + committed.Count

            match drag with
            | TaWindowDrag.Move ->
                { committed with
                    StartIndex = max 0 (min (startIndex + delta) (total - committed.Count)) }
            | TaWindowDrag.ResizeLeft ->
                let maximumStart = endExclusive - min minimumCount committed.Count
                let nextStart = max 0 (min (startIndex + delta) maximumStart)
                clampWindow minimumCount maximumCount total { StartIndex = nextStart; Count = endExclusive - nextStart }
            | _ ->
                let minimumEnd = startIndex + min minimumCount (max 1 total)
                let nextEnd = max minimumEnd (min total (endExclusive + delta))
                let nextCount = min (min maximumCount total) (nextEnd - startIndex)
                clampWindow minimumCount maximumCount total { StartIndex = nextEnd - nextCount; Count = nextCount }

    let snapNavigatorMoveDraftToPhysicalEdges total drag trackWidth selectionLeft selectionWidth pointerStartX pointerCurrentX draft =
        let invalid value = Double.IsNaN value || Double.IsInfinity value
        if
            drag <> TaWindowDrag.Move
            || total <= 0
            || draft.Count <= 0
            || trackWidth <= 0.0
            || ([ selectionLeft; selectionWidth; pointerStartX; pointerCurrentX ] |> List.exists invalid)
            || pointerCurrentX < 0.0
            || pointerCurrentX > trackWidth
        then
            draft
        else
            let translatedLeft = selectionLeft + pointerCurrentX - pointerStartX
            let translatedRight = translatedLeft + max 0.0 selectionWidth
            let edgeEpsilon = 0.001
            if translatedLeft <= edgeEpsilon then
                { draft with StartIndex = 0 }
            elif translatedRight >= trackWidth - edgeEpsilon then
                { draft with StartIndex = viewportMaximumStart total draft }
            else
                draft

    let commitWindowBounds minimumCount maximumCount total draft =
        let next = clampWindow minimumCount maximumCount total draft
        next.StartIndex = viewportMaximumStart total next, next

    let tryGlobalResidentWindow projection =
        projection.GlobalOverview
        |> Option.bind (fun overview ->
            let residentEnd = overview.ResidentStartObservationOrdinal + int64 overview.ResidentObservationCount
            if
                overview.TotalObservationCount <= 0L
                || overview.ResidentStartObservationOrdinal < 0L
                || overview.ResidentObservationCount <= 0
                || residentEnd > overview.TotalObservationCount
            then
                None
            else
                Some
                    { StartObservationOrdinal = overview.ResidentStartObservationOrdinal
                      ObservationCount = overview.ResidentObservationCount })

    let tryResidentNavigatorWindow activeReferenceLength activeWindow projection =
        match projection.GlobalOverview, tryGlobalResidentWindow projection with
        | Some overview, Some resident when overview.AxisRef = projection.ActiveDetail.BaseAxisRef ->
            let activeCount =
                max 0 (min activeReferenceLength projection.ActiveDetail.ObservationCount)
            let local =
                clampWindow
                    1
                    TaLoadedCoverageCodec.MaximumActiveDetailBars
                    activeCount
                    activeWindow
            let visibleStart =
                projection.ActiveDetail.StartObservationOrdinal + int64 local.StartIndex
            let residentOffset = visibleStart - resident.StartObservationOrdinal
            let residentVisibleEnd = residentOffset + int64 local.Count
            if
                local.Count <= 0
                || residentOffset < 0L
                || residentOffset > int64 Int32.MaxValue
                || residentVisibleEnd > int64 resident.ObservationCount
            then
                None
            else
                Some(
                    projection,
                    resident.ObservationCount,
                    { StartIndex = int residentOffset
                      Count = local.Count })
        | _ -> None

    let tryCrossAxisResidentNavigatorAuthority
        _targetStartObservationOrdinal
        _observationCount
        (_projection: TaLoadedCoverageProjection) =
        // A normalized GLOBAL ordinal cannot locate a slot on a different active/base axis.
        // Cross-axis consumers must settle through the event-time VisibleRangeChanged seam.
        None

    let residentNavigatorAuthorityMatches
        (_authority: TaResidentNavigatorAuthority)
        (_projection: TaLoadedCoverageProjection) =
        false

    let tryResidentNavigatorWindowWithAuthority
        activeReferenceLength
        activeWindow
        _authority
        (projection: TaLoadedCoverageProjection) =
        tryResidentNavigatorWindow activeReferenceLength activeWindow projection

    let globalResidentSelectionRatios (overview: TaGlobalCoverageOverview) window =
        if overview.TotalObservationCount <= 0L || window.ObservationCount <= 0 then
            0.0, 0.0
        else
            let total = float overview.TotalObservationCount
            let left = float window.StartObservationOrdinal / total
            let right = float (window.StartObservationOrdinal + int64 window.ObservationCount) / total
            clamp 0.0 1.0 left, clamp 0.0 1.0 right

    let globalOverviewBootstrapValidationErrors (overview: TaGlobalCoverageOverview) =
        if isNull (box overview) then
            [| "overview-required" |]
        else
            let anchors = if isNull overview.Anchors then [||] else overview.Anchors
            [| if overview.TotalObservationCount <= 0L then
                   yield "total-observation-count-must-be-positive"
               if String.IsNullOrWhiteSpace overview.AxisRef then
                   yield "axis-ref-required"
               if isNull overview.Anchors then
                   yield "anchors-required"
               if anchors.Length > TaLoadedCoverageCodec.MaximumOverviewAnchors then
                   yield "too-many-anchors"
               if overview.ResidentStartObservationOrdinal < 0L then
                   yield "resident-start-must-be-non-negative"
               if overview.ResidentObservationCount <= 0 then
                   yield "resident-count-must-be-positive"
               if
                   overview.TotalObservationCount > 0L
                   && overview.ResidentObservationCount > 0
                   && (int64 overview.ResidentObservationCount > overview.TotalObservationCount
                       || overview.ResidentStartObservationOrdinal
                          > overview.TotalObservationCount - int64 overview.ResidentObservationCount)
               then
                   yield "resident-window-exceeds-total"
               for index, anchor in anchors |> Array.indexed do
                   if
                       anchor.ObservationOrdinal < 0L
                       || anchor.ObservationOrdinal >= overview.TotalObservationCount
                       || String.IsNullOrWhiteSpace anchor.EventTimeUtc
                   then
                       yield "invalid-anchor-" + string index
               for index in 1 .. anchors.Length - 1 do
                   if anchors[index].ObservationOrdinal <= anchors[index - 1].ObservationOrdinal then
                       yield "anchor-ordinal-must-increase-" + string index
                   if anchors[index].EventTimeUtc.CompareTo(anchors[index - 1].EventTimeUtc) <= 0 then
                       yield "anchor-time-must-increase-" + string index |]

    let tryGlobalOverviewBootstrap overview =
        let errors = globalOverviewBootstrapValidationErrors overview
        if errors.Length = 0 then Ok overview else Error errors

    let previewGlobalResidentWindow totalObservationCount committed delta =
        let count = max 0 committed.ObservationCount
        let maximumStart = max 0L (totalObservationCount - int64 count)
        { committed with
            StartObservationOrdinal = max 0L (min maximumStart (committed.StartObservationOrdinal + delta)) }

    let globalResidentDragDelta totalObservationCount trackWidth pointerStart pointerCurrent =
        if totalObservationCount <= 0L || trackWidth <= 0.0 then
            0L
        else
            Math.Round((pointerCurrent - pointerStart) / trackWidth * float totalObservationCount)
            |> int64

    let tryGlobalResidentRelocationIntent projection window =
        projection.GlobalOverview
        |> Option.bind (fun overview ->
            let targetEnd = window.StartObservationOrdinal + int64 window.ObservationCount
            if
                window.ObservationCount <> overview.ResidentObservationCount
                || window.StartObservationOrdinal < 0L
                || targetEnd > overview.TotalObservationCount
            then
                None
            else
                TaLoadedCoverageCodec.tryResidentRelocationIntent
                    (Some projection.CoverageRevision)
                    (projection.QueryGeneration + 1L)
                    window.StartObservationOrdinal
                    window.ObservationCount)

    let tryMainPlotResidentRelocationIntent delta projection =
        match projection.GlobalOverview, tryGlobalResidentWindow projection with
        | Some overview, Some committed ->
            let draft =
                previewGlobalResidentWindow
                    overview.TotalObservationCount
                    committed
                    (int64 delta)
            if draft = committed then
                None
            else
                tryGlobalResidentRelocationIntent projection draft
                |> Option.map (fun intent -> draft, intent)
        | _ -> None

    let globalResidentProjectionMatches intent projection =
        match intent.ExpectedCoverageRevision, intent.StartObservationOrdinal, projection.GlobalOverview with
        | Some expectedRevision, Some targetStart, Some overview ->
            projection.CoverageRevision > expectedRevision
            && projection.QueryGeneration = intent.QueryGeneration
            && overview.ResidentStartObservationOrdinal = targetStart
            && overview.ResidentObservationCount = intent.ObservationCount
        | _ -> false

    let innerViewportAfterResidentRelocation residentObservationCount innerWindow =
        clampWindow 1 Int32.MaxValue residentObservationCount innerWindow

    let documentMaximumVisibleBars fallbackMaximum (defaultView: Map<string, SduiValue>) =
        TaLoadedCoverageCodec.tryMaximumVisibleBars defaultView
        |> Option.defaultValue fallbackMaximum
        |> clamp 1 TaLoadedCoverageCodec.MaximumActiveDetailBars

    let tryLoadedCoverage defaultView =
        match TaLoadedCoverageCodec.tryDecode defaultView with
        | Ok(Some projection) -> Some projection
        | _ -> None

    let tryLoadedCoverageResolved defaultView data =
        match TaLoadedCoverageCodec.tryDecodeResolved defaultView data with
        | Ok(Some projection) -> Some projection
        | _ -> None

    // Runtime patches replace immutable SduiValue objects. Keep only the current
    // coverage object, never the whole Data map; each renderer owns its reader.
    let createLoadedCoverageReader () =
        let mutable previous: (SduiValue * TaLoadedCoverageProjection option) option = None
        fun defaultView data ->
            let raw =
                match TaLoadedCoverageCodec.tryDataRef defaultView with
                | Error _ -> None
                | Ok(Some dataRef) -> Map.tryFind dataRef data
                | Ok None -> Map.tryFind TaLoadedCoverageCodec.DefaultViewKey defaultView
            match raw with
            | None ->
                previous <- None
                None
            | Some value ->
                match previous with
                | Some(cachedValue, projection) when Object.ReferenceEquals(cachedValue, value) -> projection
                | _ ->
                    let projection = tryLoadedCoverageResolved defaultView data
                    previous <- Some(value, projection)
                    projection

    let authoritativeGlobalOverviewReady requiresGlobalOverview (state: RuntimeState) =
        match state.Document with
        | None -> false
        | Some _ when not requiresGlobalOverview -> true
        | Some document ->
            tryLoadedCoverageResolved document.DefaultView state.Data
            |> Option.bind _.GlobalOverview
            |> Option.isSome

    let isStaleCoverageCandidate pendingQueryGeneration defaultView =
        tryLoadedCoverage defaultView
        |> Option.exists (fun projection -> projection.QueryGeneration < pendingQueryGeneration)

    let navigationDomainCount projection =
        match projection.GlobalOverview with
        | Some overview -> overview.TotalObservationCount
        | None -> TaLoadedCoverageCodec.observationDomainCount projection

    let coverageNavigatorWindow activeReferenceLength activeWindow projection =
        match projection.GlobalOverview with
        | Some _ -> tryResidentNavigatorWindow activeReferenceLength activeWindow projection
        | None ->
            let domainCount = navigationDomainCount projection
            if domainCount <= 0L || domainCount > int64 Int32.MaxValue then
                None
            else
                let local = clampWindow 1 TaLoadedCoverageCodec.MaximumActiveDetailBars activeReferenceLength activeWindow
                let globalStart = projection.ActiveDetail.StartObservationOrdinal + int64 local.StartIndex
                if globalStart < 0L || globalStart > int64 Int32.MaxValue then
                    None
                else
                    Some(
                        projection,
                        int domainCount,
                        { StartIndex = int globalStart
                          Count = local.Count })

    let coverageNavigatorWindowWithAuthority
        activeReferenceLength
        activeWindow
        authority
        projection =
        match projection.GlobalOverview with
        | Some _ ->
            tryResidentNavigatorWindowWithAuthority
                activeReferenceLength
                activeWindow
                authority
                projection
        | None -> coverageNavigatorWindow activeReferenceLength activeWindow projection

    let tryCoverageNavigatorWindow activeReferenceLength activeWindow defaultView =
        tryLoadedCoverage defaultView
        |> Option.bind (coverageNavigatorWindow activeReferenceLength activeWindow)

    let resolveNavigatorGestureDomain
        minimumCount
        maximumCount
        activeReferenceLength
        activeWindow
        authority
        projection =
        match
            coverageNavigatorWindowWithAuthority
                activeReferenceLength
                activeWindow
                authority
                projection
        with
        | Some(_, total, committed) ->
            { DomainCount = total
              CommittedWindow = committed
              UsesResidentAuthority = true }
        | None ->
            let total = max 0 activeReferenceLength
            { DomainCount = total
              CommittedWindow = clampWindow minimumCount maximumCount total activeWindow
              UsesResidentAuthority = false }

    let tryCoverageNavigatorWindowResolved activeReferenceLength activeWindow defaultView data =
        tryLoadedCoverageResolved defaultView data
        |> Option.bind (coverageNavigatorWindow activeReferenceLength activeWindow)

    let tryLocalWindowForLoadedCoverage activeReferenceLength projection globalWindow =
        let activeStart = projection.ActiveDetail.StartObservationOrdinal
        let activeCount = max 0 (min activeReferenceLength projection.ActiveDetail.ObservationCount)
        let activeEnd = activeStart + int64 activeCount
        let targetStart = int64 globalWindow.StartIndex
        let targetEnd = targetStart + int64 globalWindow.Count

        if
            activeReferenceLength <= 0
            || globalWindow.Count <= 0
            || targetStart < activeStart
            || targetEnd > activeEnd
        then
            None
        else
            let localStart = targetStart - activeStart
            if localStart < 0L || localStart > int64 Int32.MaxValue then
                None
            else
                Some
                    { StartIndex = int localStart
                      Count = globalWindow.Count }

    let tryLoadedCoverageWindowIntentAt projection targetStart targetCount =
        let domainCount = navigationDomainCount projection
        let targetEnd = targetStart + int64 targetCount

        if
            domainCount <= 0L
            || targetCount <= 0
            || targetCount > TaLoadedCoverageCodec.MaximumActiveDetailBars
            || targetStart < 0L
            || targetEnd > domainCount
        then
            None
        else
            let direction =
                match projection.GlobalOverview with
                | Some resident when targetStart < resident.ResidentStartObservationOrdinal ->
                    Some PulseTrade.Comm.Spa.Dynamic.Contracts.TaCoverageDirection.Earlier
                | Some resident when targetEnd > resident.ResidentStartObservationOrdinal + int64 resident.ResidentObservationCount ->
                    Some PulseTrade.Comm.Spa.Dynamic.Contracts.TaCoverageDirection.Later
                | _ -> None
            TaLoadedCoverageCodec.tryWindowIntent
                direction
                (Some projection.CoverageRevision)
                (projection.QueryGeneration + 1L)
                (Some targetStart)
                targetCount

    let tryLoadedCoverageWindowIntent projection globalWindow =
        tryLoadedCoverageWindowIntentAt projection (int64 globalWindow.StartIndex) globalWindow.Count

    let tryResidentCoverageWindowIntent projection residentWindow =
        tryGlobalResidentWindow projection
        |> Option.bind (fun resident ->
            let targetEnd = int64 residentWindow.StartIndex + int64 residentWindow.Count
            if
                residentWindow.StartIndex < 0
                || residentWindow.Count <= 0
                || targetEnd > int64 resident.ObservationCount
            then
                None
            else
                tryLoadedCoverageWindowIntentAt
                    projection
                    (resident.StartObservationOrdinal + int64 residentWindow.StartIndex)
                    residentWindow.Count)

    let tryNavigatorGestureCoverageIntent domain projection window =
        if domain.UsesResidentAuthority then
            match projection.GlobalOverview with
            | Some _ -> tryResidentCoverageWindowIntent projection window
            | None -> tryLoadedCoverageWindowIntent projection window
        else
            None

    let residentGestureScopeMatches (snapshot: TaLoadedCoverageProjection) (current: TaLoadedCoverageProjection) =
        snapshot.CoverageIdentity = current.CoverageIdentity
        && current.CoverageRevision >= snapshot.CoverageRevision
        && current.QueryGeneration >= snapshot.QueryGeneration
        && match snapshot.GlobalOverview, current.GlobalOverview with
           | Some before, Some after ->
               before.ResidentStartObservationOrdinal = after.ResidentStartObservationOrdinal
               && before.ResidentObservationCount = after.ResidentObservationCount
           | None, None ->
               snapshot.ActiveDetail.BaseAxisRef = current.ActiveDetail.BaseAxisRef
               && snapshot.OverviewAxisRef = current.OverviewAxisRef
               && snapshot.Segments = current.Segments
               && snapshot.TotalObservationCount = current.TotalObservationCount
           | _ -> false

    let tryAdjacentCoverageIntent (direction: TaCoverageDirection) maximumVisibleBars activeReferenceLength activeWindow projection =
        let local = clampWindow 1 maximumVisibleBars activeReferenceLength activeWindow
        let count = max 1 (min maximumVisibleBars local.Count)
        let currentStart = projection.ActiveDetail.StartObservationOrdinal + int64 local.StartIndex
        let domainCount = navigationDomainCount projection
        let targetStart =
            match direction with
            | TaCoverageDirection.Earlier -> max 0L (currentStart - int64 count)
            | TaCoverageDirection.Later -> min (max 0L (domainCount - int64 count)) (currentStart + int64 count)

        let contractDirection =
            match direction with
            | TaCoverageDirection.Earlier -> PulseTrade.Comm.Spa.Dynamic.Contracts.TaCoverageDirection.Earlier
            | TaCoverageDirection.Later -> PulseTrade.Comm.Spa.Dynamic.Contracts.TaCoverageDirection.Later

        TaLoadedCoverageCodec.tryWindowIntent
            (Some contractDirection)
            (Some projection.CoverageRevision)
            (projection.QueryGeneration + 1L)
            (Some targetStart)
            count

    let tryMainPlotPanCoverageIntent maximumVisibleBars activeReferenceLength activeWindow delta projection =
        let local = clampWindow 1 maximumVisibleBars activeReferenceLength activeWindow
        let count = max 1 (min maximumVisibleBars local.Count)
        let currentStart =
            match tryCoverageActiveLocalWindow activeReferenceLength projection with
            | Some activeLocal ->
                projection.ActiveDetail.StartObservationOrdinal + int64 (local.StartIndex - activeLocal.StartIndex)
            | None ->
                match projection.GlobalOverview with
                | Some overview when overview.AxisRef <> projection.ActiveDetail.BaseAxisRef ->
                    projection.ActiveDetail.StartObservationOrdinal
                | _ -> projection.ActiveDetail.StartObservationOrdinal + int64 local.StartIndex
        let domainCount = navigationDomainCount projection
        let maximumStart = max 0L (domainCount - int64 count)
        let targetStart = max 0L (min maximumStart (currentStart + int64 delta))
        let contractDirection =
            if targetStart < currentStart then
                Some PulseTrade.Comm.Spa.Dynamic.Contracts.TaCoverageDirection.Earlier
            elif targetStart > currentStart then
                Some PulseTrade.Comm.Spa.Dynamic.Contracts.TaCoverageDirection.Later
            else
                None

        contractDirection
        |> Option.bind (fun direction ->
            TaLoadedCoverageCodec.tryWindowIntent
                (Some direction)
                (Some projection.CoverageRevision)
                (projection.QueryGeneration + 1L)
                (Some targetStart)
                count
            |> Option.map (fun intent ->
                { intent with
                    Purpose = TaCoverageWindowPurpose.MainPlotPan }))

    let tryCoverageIntentReanchorWindow
        minimumVisibleBars
        maximumVisibleBars
        activeReferenceLength
        targetStartObservationOrdinal
        observationCount
        projection =
        let activeCount = max 0 (min activeReferenceLength projection.ActiveDetail.ObservationCount)
        let activeStart = projection.ActiveDetail.StartObservationOrdinal
        let targetEnd = targetStartObservationOrdinal + int64 observationCount
        let activeEnd = activeStart + int64 activeCount
        let targetCoveredByCrossAxisResident =
            match projection.GlobalOverview with
            | Some overview when overview.AxisRef <> projection.ActiveDetail.BaseAxisRef ->
                let residentEnd =
                    overview.ResidentStartObservationOrdinal
                    + int64 overview.ResidentObservationCount
                targetStartObservationOrdinal >= overview.ResidentStartObservationOrdinal
                && targetEnd <= residentEnd
            | _ -> false

        if
            observationCount <= 0
            || activeCount <= 0
        then
            None
        elif targetCoveredByCrossAxisResident then
            tryCoverageActiveLocalWindow activeReferenceLength projection
            |> Option.map (fun activeLocal ->
                clampWindow
                    minimumVisibleBars
                    maximumVisibleBars
                    activeReferenceLength
                    { StartIndex = activeLocal.StartIndex
                      Count = min observationCount activeCount })
        elif
            targetStartObservationOrdinal < activeStart
            || targetEnd > activeEnd
        then
            None
        else
            let localStart = targetStartObservationOrdinal - activeStart
            if localStart < 0L || localStart > int64 Int32.MaxValue then
                None
            else
                tryCoverageActiveLocalWindow activeReferenceLength projection
                |> Option.map (fun activeLocal ->
                    clampWindow
                        minimumVisibleBars
                        maximumVisibleBars
                        activeReferenceLength
                        { StartIndex = activeLocal.StartIndex + int localStart
                          Count = observationCount })

    let coverageIntentProjectionSettlement
        minimumVisibleBars
        maximumVisibleBars
        activeReferenceLength
        targetStartObservationOrdinal
        observationCount
        (pendingQueryGeneration: int64)
        actionPending
        (projection: TaLoadedCoverageProjection) =
        if projection.QueryGeneration < pendingQueryGeneration then
            TaCoverageIntentProjectionSettlement.Await
        else
            match
                tryCoverageIntentReanchorWindow
                    minimumVisibleBars
                    maximumVisibleBars
                    activeReferenceLength
                    targetStartObservationOrdinal
                    observationCount
                    projection
            with
            | Some window -> TaCoverageIntentProjectionSettlement.Reanchor window
            | None when actionPending -> TaCoverageIntentProjectionSettlement.Await
            | None -> TaCoverageIntentProjectionSettlement.Reject

    let tryResidentAdjacentCoverageIntent (direction: TaCoverageDirection) maximumVisibleBars residentWindow projection =
        tryGlobalResidentWindow projection
        |> Option.bind (fun resident ->
            let local = clampWindow 1 maximumVisibleBars resident.ObservationCount residentWindow
            let count = max 1 (min maximumVisibleBars local.Count)
            let residentPageCount = max count (min maximumVisibleBars resident.ObservationCount)
            let residentEnd = resident.StartObservationOrdinal + int64 resident.ObservationCount
            let domainCount = navigationDomainCount projection
            let targetStart =
                match direction with
                | TaCoverageDirection.Earlier -> max 0L (resident.StartObservationOrdinal - int64 residentPageCount)
                | TaCoverageDirection.Later -> min (max 0L (domainCount - int64 count)) (residentEnd - int64 count + int64 residentPageCount)
            let contractDirection =
                match direction with
                | TaCoverageDirection.Earlier -> PulseTrade.Comm.Spa.Dynamic.Contracts.TaCoverageDirection.Earlier
                | TaCoverageDirection.Later -> PulseTrade.Comm.Spa.Dynamic.Contracts.TaCoverageDirection.Later
            TaLoadedCoverageCodec.tryWindowIntent
                (Some contractDirection)
                (Some projection.CoverageRevision)
                (projection.QueryGeneration + 1L)
                (Some targetStart)
                count)

    let tryViewAllCoverageIntent maximumVisibleBars projection =
        let domainCount = navigationDomainCount projection
        let boundedMaximum = max 1 (min TaLoadedCoverageCodec.MaximumActiveDetailBars maximumVisibleBars)
        if domainCount <= 0L then
            None
        else
            let count = int (min domainCount (int64 boundedMaximum))
            let targetStart = max 0L (domainCount - int64 count)
            TaLoadedCoverageCodec.tryWindowIntent
                None
                (Some projection.CoverageRevision)
                (projection.QueryGeneration + 1L)
                (Some targetStart)
                count

    let tryLoadedCoverageEdgeIntent edge requestedCount maximumVisibleBars projection =
        let domainCount = navigationDomainCount projection
        let boundedMaximum = max 1 (min TaLoadedCoverageCodec.MaximumActiveDetailBars maximumVisibleBars)
        if domainCount <= 0L then
            None
        else
            let count = int (min domainCount (int64 (max 1 (min boundedMaximum requestedCount))))
            let startOrdinal, direction =
                match edge with
                | TaLoadedCoverageEdge.Start -> 0L, PulseTrade.Comm.Spa.Dynamic.Contracts.TaCoverageDirection.Earlier
                | TaLoadedCoverageEdge.End -> max 0L (domainCount - int64 count), PulseTrade.Comm.Spa.Dynamic.Contracts.TaCoverageDirection.Later
            TaLoadedCoverageCodec.tryWindowIntent
                (Some direction)
                (Some projection.CoverageRevision)
                (projection.QueryGeneration + 1L)
                (Some startOrdinal)
                count

    let overviewPointsFromCandles (points: TaCandlePoint array) =
        points
        |> Array.mapi (fun index point -> index, point)
        |> Array.choose (fun (index, point) ->
            if
                finiteNumber point.Open
                && finiteNumber point.High
                && finiteNumber point.Low
                && finiteNumber point.Close
                && finiteNumber point.Volume
            then
                Some
                    { Timestamp = point.Timestamp
                      Open = point.Open
                      High = Some point.High
                      Low = Some point.Low
                      Close = point.Close
                      Volume = point.Volume
                      SourceStartIndex = index
                      SourceEndExclusive = index + 1 }
            else
                None)

    let compactOverviewCandles maximumCount (values: TaOverviewCandlePoint array) =
        let finiteValues =
            values
            |> Array.choose (fun value ->
                if finiteNumber value.Open && finiteNumber value.Close && finiteNumber value.Volume then
                    let authoredWick =
                        match value.High, value.Low with
                        | Some high, Some low when finiteNumber high && finiteNumber low -> Some(high, low)
                        | _ -> None
                    Some
                        { value with
                            High = authoredWick |> Option.map fst
                            Low = authoredWick |> Option.map snd }
                else
                    None)

        if maximumCount <= 0 || finiteValues.Length = 0 then
            [||]
        elif finiteValues.Length <= maximumCount then
            Array.copy finiteValues
        else
            Array.init maximumCount (fun bucketIndex ->
                let startIndex = bucketIndex * finiteValues.Length / maximumCount
                let endExclusive = (bucketIndex + 1) * finiteValues.Length / maximumCount
                let first = finiteValues[startIndex]
                let last = finiteValues[endExclusive - 1]
                let mutable allHaveWicks = true
                let mutable high: float option = None
                let mutable low: float option = None
                let mutable volume = 0.0
                for index in startIndex .. endExclusive - 1 do
                    let point = finiteValues[index]
                    volume <- volume + point.Volume
                    match point.High, point.Low with
                    | Some pointHigh, Some pointLow ->
                        high <- Some(high |> Option.map (fun current -> max current pointHigh) |> Option.defaultValue pointHigh)
                        low <- Some(low |> Option.map (fun current -> min current pointLow) |> Option.defaultValue pointLow)
                    | _ -> allHaveWicks <- false
                { Timestamp = last.Timestamp
                  Open = first.Open
                  High = if allHaveWicks then high else None
                  Low = if allHaveWicks then low else None
                  Close = last.Close
                  Volume = volume
                  SourceStartIndex = first.SourceStartIndex
                  SourceEndExclusive = last.SourceEndExclusive })

    let overviewPointsForAnchors (anchors: TaOverviewAnchor array) =
        let scalar field fields =
            fields |> Map.tryFind field |> Option.bind (function SduiValue.Number value -> Some value | _ -> None)

        anchors
        |> Array.mapi (fun index anchor -> index, anchor)
        |> Array.choose (fun (index, anchor) ->
            match anchor.Value with
            | SduiValue.Number value when finiteNumber value ->
                Some
                    { Timestamp = anchor.EventTimeUtc
                      Open = value
                      High = None
                      Low = None
                      Close = value
                      Volume = 0.0
                      SourceStartIndex = index
                      SourceEndExclusive = index + 1 }
            | SduiValue.Object fields ->
                scalar "close" fields
                |> Option.bind (fun closeValue ->
                    if not (finiteNumber closeValue) then None
                    else
                        let openValue = scalar "open" fields |> Option.defaultValue closeValue
                        let explicitWick =
                            match scalar "high" fields, scalar "low" fields with
                            | Some highValue, Some lowValue when finiteNumber highValue && finiteNumber lowValue -> Some(highValue, lowValue)
                            | _ -> None
                        let volumeValue = scalar "volume" fields |> Option.defaultValue 0.0
                        if not (finiteNumber openValue) || not (finiteNumber volumeValue) then None
                        else
                            Some
                                { Timestamp = anchor.EventTimeUtc
                                  Open = openValue
                                  High = explicitWick |> Option.map fst
                                  Low = explicitWick |> Option.map snd
                                  Close = closeValue
                                  Volume = volumeValue
                                  SourceStartIndex = index
                                  SourceEndExclusive = index + 1 })
            | _ -> None)

    let overviewPointsForCoverage projection =
        overviewPointsForAnchors projection.OverviewAnchors

    let tryOverviewTimeline projection =
        let parsed = projection.OverviewAnchors |> Array.map (fun anchor -> tryUtcTimestamp anchor.EventTimeUtc)
        if parsed |> Array.exists Option.isNone then
            None
        else
            let timeline = parsed |> Array.choose id
            if timeline |> Array.pairwise |> Array.exists (fun (left, right) -> left >= right) then None
            else Some timeline

    let usesCrossAxisNavigatorEventTimeline (activeTimeline: string array) projection =
        match projection.GlobalOverview, tryOverviewTimeline projection with
        | Some overview, Some overviewTimeline
            when overview.AxisRef <> projection.ActiveDetail.BaseAxisRef
                 && projection.OverviewAxisRef = projection.ActiveDetail.BaseAxisRef
                 && overviewTimeline.Length = activeTimeline.Length
                 && overviewTimeline.Length > 0 -> true
        | _ -> false

    let navigatorEventTimeline (activeTimeline: string array) projection =
        if usesCrossAxisNavigatorEventTimeline activeTimeline projection then
            projection.OverviewAnchors |> Array.map _.EventTimeUtc
        else
            activeTimeline

    let eventTimeSlot (timeline: string array) eventTime =
        match tryUtcTimestamp eventTime with
        | None -> None
        | Some target ->
            if timeline.Length = 0 then
                None
            else
                let index = upperTimestampBound timeline target - 1
                if index < 0 then None else Some(min (timeline.Length - 1) index)

    let tryOverviewNavigatorWindow projection (activeReferenceTimeline: string array) activeWindow =
        if projection.OverviewAxisRef = projection.ActiveDetail.BaseAxisRef then
            None
        else
            match tryOverviewTimeline projection with
            | None -> None
            | Some overviewTimeline when overviewTimeline.Length = 0 || activeReferenceTimeline.Length = 0 -> None
            | Some overviewTimeline ->
                let detail = clampWindow 1 TaLoadedCoverageCodec.MaximumActiveDetailBars activeReferenceTimeline.Length activeWindow
                if detail.Count <= 0 then
                    None
                else
                    let first = activeReferenceTimeline[detail.StartIndex]
                    let last = activeReferenceTimeline[detail.StartIndex + detail.Count - 1]
                    match tryUtcTimestamp first, tryUtcTimestamp last with
                    | Some _, Some _ ->
                        match eventTimeSlot overviewTimeline first, eventTimeSlot overviewTimeline last with
                        | Some firstSlot, Some lastSlot ->
                            let lastExclusive = min overviewTimeline.Length (max (firstSlot + 1) (lastSlot + 1))
                            Some { StartIndex = firstSlot; Count = lastExclusive - firstSlot }
                        | _ -> None
                    | _ -> None

    let tryOverviewNavigatorGestureDomain projection activeReferenceTimeline activeWindow =
        tryOverviewNavigatorWindow projection activeReferenceTimeline activeWindow
        |> Option.map (fun window ->
            { DomainCount = projection.OverviewAnchors.Length
              CommittedWindow = window
              UsesResidentAuthority = false })

    let overviewMatchesActiveIntervals (document: TaWorkspaceDocument) prepared (activeReferenceTimeline: string array) projection =
        let total = projection.OverviewAnchors.Length
        let basePoints =
            document.BaseRowId
            |> Option.bind (fun rowId -> document.Rows |> Array.tryFind (fun row -> row.Visible && row.RowId = rowId))
            |> Option.bind (fun row ->
                let traces = effectiveTraces row |> Array.filter _.Visible
                traces
                |> Array.tryFind (fun trace -> trace.DataRef = row.DataRef)
                |> Option.orElseWith (fun () -> traces |> Array.tryHead))
            |> Option.map (fun trace ->
                let dataRef = trace.CandleDataRefs |> Option.map _.OpenRef |> Option.defaultValue trace.DataRef
                resolvedSeriesPrepared dataRef prepared)
        match tryOverviewTimeline projection, basePoints, Map.tryFind projection.OverviewAxisRef prepared.ResolvedAxes with
        | Some overviewTimeline, Some points, Some overviewAxis
            when total > 0
                 && total = activeReferenceTimeline.Length
                 && total = points.Length
                 && total = overviewAxis.Points.Count ->
            let overviewPoints = overviewAxis.Points |> Map.toArray |> Array.map snd
            let sameObservationSequence =
                Seq.init total id
                |> Seq.forall (fun index ->
                    match points[index].Temporal with
                    | None -> false
                    | Some active ->
                        let overview = overviewPoints[index]
                        match tryUtcTimestamp active.IntervalStartUtc, tryUtcTimestamp active.IntervalEndUtc,
                              tryUtcTimestamp overview.IntervalStartUtc, tryUtcTimestamp overview.IntervalEndUtc,
                              tryUtcTimestamp (presentationTimestamp active), tryUtcTimestamp activeReferenceTimeline[index],
                              tryUtcTimestamp (presentationTimestamp overview) with
                        | Some activeStart, Some activeEnd, Some overviewStart, Some overviewEnd,
                          Some activeTime, Some referenceTime, Some overviewTime ->
                            activeStart < activeEnd
                            && activeStart = overviewStart
                            && activeEnd = overviewEnd
                            && active.ScaleKey = overview.ScaleKey
                            && activeStart = overviewTimeline[index]
                            && overviewTime = overviewTimeline[index]
                            && activeTime = referenceTime
                            && activeStart <= activeTime && activeTime < activeEnd
                        | _ -> false)
            sameObservationSequence
        | _ -> false

    let overviewNavigatorMaximumCount maximumCount document prepared activeReferenceTimeline projection =
        let total = projection.OverviewAnchors.Length
        if overviewMatchesActiveIntervals document prepared activeReferenceTimeline projection then
            min total (max 1 maximumCount)
        else total

    let tryOverviewLocalMovePreview maximumCount document prepared projection drag activeCount (window: TaVisibleWindow) =
        let timeline = referenceTimelineForDocumentPrepared document prepared
        // Overview anchors and active labels differ for aggregated candles. Reuse
        // the full interval/scale/order proof; never copy cross-axis indices blindly.
        if drag = TaWindowDrag.Move
           && window.Count = activeCount
           && window.Count > 0 && window.Count <= maximumCount
           && window.Count <= timeline.Length
           && window.StartIndex >= 0 && window.StartIndex <= timeline.Length - window.Count
           && overviewMatchesActiveIntervals document prepared timeline projection then
            Some window
        else None

    let navigatorResizeHandleGeometry width selectionX selectionWidth =
        if not (finiteNumber width && finiteNumber selectionX && finiteNumber selectionWidth)
           || width <= 0.0 || selectionWidth <= 0.0 then
            0.0, 0.0, 0.0
        else
            let x = max 0.0 (min width selectionX)
            let selectedWidth = min selectionWidth (width - x)
            // At a track edge, clamping two fixed hit areas can cover the entire
            // narrow selection. Leave its center available for a Move gesture.
            let handleWidth = min 8.0 (selectedWidth / 3.0)
            max 0.0 (min (width - handleWidth) (x - handleWidth / 2.0)),
            max 0.0 (min (width - handleWidth) (x + selectedWidth - handleWidth / 2.0)),
            handleWidth

    let overviewSelectionRatios projection activeReferenceTimeline activeWindow =
        tryOverviewNavigatorWindow projection activeReferenceTimeline activeWindow
        |> Option.map (fun window ->
            float window.StartIndex / float projection.OverviewAnchors.Length,
            float (window.StartIndex + window.Count) / float projection.OverviewAnchors.Length)

    let overviewSelectionRatiosForGlobalWindow projection (activeReferenceTimeline: string array) globalWindow =
        tryLocalWindowForLoadedCoverage activeReferenceTimeline.Length projection globalWindow
        |> Option.bind (overviewSelectionRatios projection activeReferenceTimeline)

    let selectionRatios total window =
        if total <= 0 || window.Count <= 0 then
            0.0, 0.0
        else
            let bounded = clampWindow 1 Int32.MaxValue total window
            float bounded.StartIndex / float total,
            float (bounded.StartIndex + bounded.Count) / float total

    let visibleBoundaryTimes (timeline: string array) window =
        if timeline.Length = 0 || window.Count <= 0 then None
        else
            let bounded = clampWindow 1 Int32.MaxValue timeline.Length window
            Some(timeline[bounded.StartIndex], timeline[bounded.StartIndex + bounded.Count - 1])

    let selectionBoundaryTimes (timeline: string array) (left, right) =
        if timeline.Length = 0 || not (finiteNumber left && finiteNumber right) || right <= left then None
        else
            let stableSlot ratio =
                let slot = max 0.0 (min 1.0 ratio) * float timeline.Length
                let integer = Math.Round slot
                // Normalized start + delta can cancel near zero while retaining absolute
                // ratio error from values of magnitude one. Keep the eight-epsilon budget
                // for division/addition/scaling, then convert it to slots using axis length.
                // At 4500 slots this is below 8e-12 of one slot; real fractions keep floor/ceil.
                // Display conversion only: gesture and settlement coordinates are unchanged.
                let tolerance = 8.0 * 2.220446049250313e-16 * float timeline.Length
                if abs (slot - integer) <= tolerance then integer else slot
            let first = int(Math.Floor(stableSlot left))
            let lastExclusive = int(Math.Ceiling(stableSlot right))
            visibleBoundaryTimes timeline {StartIndex=first;Count=lastExclusive-first}

    // Display only: sparse, sorted real anchors cannot supply an exact market
    // time for every GLOBAL ordinal. Never use these labels as navigation input.
    let globalResidentBoundaryTimes (anchors: TaOverviewAnchor array) (window: TaResidentCoverageWindow) =
        if anchors.Length=0 || window.StartObservationOrdinal<0L || window.ObservationCount<=0
           || window.StartObservationOrdinal>Int64.MaxValue-int64(window.ObservationCount-1) then None
        else
            let at ordinal =
                let mutable low = 0
                let mutable high = anchors.Length
                while low < high do
                    let middle = low + (high-low)/2
                    if anchors[middle].ObservationOrdinal <= ordinal then low <- middle+1 else high <- middle
                anchors[max 0 (low-1)].EventTimeUtc
            Some(at window.StartObservationOrdinal, at (window.StartObservationOrdinal+int64(window.ObservationCount-1)))

    let navigatorPreviewCanClear draftPresent dragging coveragePending eventRangePending queued =
        not (draftPresent || dragging || coveragePending || eventRangePending || queued)

    let navigatorSelectionRatiosForRenderWithAuthority
        activeGestureOverride
        (projection: TaLoadedCoverageProjection option)
        (activeReferenceTimeline: string array)
        activeWindow
        localDraft
        authority
        =
        match activeGestureOverride with
        | Some ratios -> ratios
        | None ->
            match projection with
            | Some current ->
                match overviewSelectionRatios current activeReferenceTimeline (localDraft |> Option.defaultValue activeWindow) with
                | Some ratios -> ratios
                | None ->
                    match coverageNavigatorWindowWithAuthority activeReferenceTimeline.Length activeWindow authority current with
                    | Some(_, total, committed) ->
                        localDraft
                        |> Option.defaultValue committed
                        |> selectionRatios total
                    | None ->
                        localDraft
                        |> Option.defaultValue activeWindow
                        |> selectionRatios activeReferenceTimeline.Length
            | _ ->
                localDraft
                |> Option.defaultValue activeWindow
                |> selectionRatios activeReferenceTimeline.Length

    let navigatorSelectionRatiosForRender
        activeGestureOverride
        projection
        activeReferenceTimeline
        activeWindow
        localDraft =
        navigatorSelectionRatiosForRenderWithAuthority
            activeGestureOverride
            projection
            activeReferenceTimeline
            activeWindow
            localDraft
            None

    let navigatorBoundaryDirection total committed drag rawDelta : TaCoverageDirection option =
        if total <= 0 || committed.Count <= 0 then
            None
        else
            let startIndex = committed.StartIndex
            let endExclusive = startIndex + committed.Count
            let requestedStart, requestedEnd =
                match drag with
                | TaWindowDrag.Move -> startIndex + rawDelta, endExclusive + rawDelta
                | TaWindowDrag.ResizeLeft -> startIndex + rawDelta, endExclusive
                | TaWindowDrag.ResizeRight -> startIndex, endExclusive + rawDelta
                | _ -> startIndex, endExclusive
            if requestedStart < 0 then Some TaCoverageDirection.Earlier
            elif requestedEnd > total then Some TaCoverageDirection.Later
            else None

    let navigatorGestureDeltaForDomain total deltaRatio =
        if
            total <= 0
            || Double.IsNaN deltaRatio
            || Double.IsInfinity deltaRatio
        then
            0
        else
            int (Math.Round(deltaRatio * float total))

    let residentNavigatorBoundaryDirection total committed drag rawDelta pointerX trackWidth =
        match navigatorBoundaryDirection total committed drag rawDelta with
        | Some TaCoverageDirection.Earlier when trackWidth > 0.0 && pointerX < 0.0 -> Some TaCoverageDirection.Earlier
        | Some TaCoverageDirection.Later when trackWidth > 0.0 && pointerX > trackWidth -> Some TaCoverageDirection.Later
        | _ -> None

    let navigatorGestureBoundaryDirection hasGlobalResidentTrack total committed drag rawDelta pointerX trackWidth =
        if hasGlobalResidentTrack then
            residentNavigatorBoundaryDirection total committed drag rawDelta pointerX trackWidth
        else
            navigatorBoundaryDirection total committed drag rawDelta

    let optimisticViewportAfterActionSettlement queuedIntent draft =
        if queuedIntent then draft else None

    let optimisticCoverageViewportAfterProjection actionPending queuedIntent draft =
        optimisticViewportAfterActionSettlement (actionPending || queuedIntent) draft

    let navigatorSelectionBounds trackWidth (leftRatio, rightRatio) =
        let width = max 0.0 trackWidth
        let left = max 0.0 (min 1.0 leftRatio) * width
        let right = max left (max 0.0 (min 1.0 rightRatio) * width)
        left, right - left

    let navigatorDragAnchorClientX trackLeft trackWidth ratios drag pointerClientX =
        if trackWidth <= 0.0 then
            pointerClientX
        else
            let selectionLeft, selectionWidth = navigatorSelectionBounds trackWidth ratios
            match drag with
            | TaWindowDrag.ResizeLeft -> trackLeft + selectionLeft
            | TaWindowDrag.ResizeRight -> trackLeft + selectionLeft + selectionWidth
            | _ -> pointerClientX

    let navigatorMinimumSelectionBounds trackWidth minimumWidth ratios =
        let trackWidth = max 0.0 trackWidth
        if trackWidth <= 0.0 then
            0.0, 0.0
        else
            let semanticLeft, semanticWidth = navigatorSelectionBounds trackWidth ratios
            let center = semanticLeft + semanticWidth / 2.0
            let visualWidth = max semanticWidth (min trackWidth (max 0.0 minimumWidth))
            center - visualWidth / 2.0, visualWidth

    let navigatorMinimumCssSelectionBounds viewBoxWidth renderedTrackWidth minimumCssWidth ratios =
        let minimumViewBoxWidth =
            if renderedTrackWidth <= 0.0 then 0.0
            else max 0.0 minimumCssWidth / renderedTrackWidth * max 0.0 viewBoxWidth
        navigatorMinimumSelectionBounds viewBoxWidth minimumViewBoxWidth ratios

    let navigatorDragMode trackWidth hitTargetWidth (leftRatio, rightRatio) pointerX =
        if trackWidth <= 0.0 || hitTargetWidth <= 0.0 then
            None
        else
            let left, selectionWidth = navigatorSelectionBounds trackWidth (leftRatio, rightRatio)
            let right = left + selectionWidth
            let radius = min (trackWidth / 2.0) (hitTargetWidth / 2.0)
            let interactionLeft = max 0.0 (left - radius)
            let interactionRight = min trackWidth (right + radius)

            if pointerX < interactionLeft || pointerX > interactionRight then
                None
            elif selectionWidth < radius * 2.0 then
                // Keep an interior move zone while preserving both visible edges as
                // resize targets, including when the selection touches a track edge.
                let edgeZone = selectionWidth / 3.0
                let leftEnd = left + edgeZone
                let rightStart = right - edgeZone
                if pointerX <= leftEnd then Some TaWindowDrag.ResizeLeft
                elif pointerX >= rightStart then Some TaWindowDrag.ResizeRight
                else Some TaWindowDrag.Move
            elif abs (pointerX - left) <= radius then
                Some TaWindowDrag.ResizeLeft
            elif abs (pointerX - right) <= radius then
                Some TaWindowDrag.ResizeRight
            elif pointerX >= left && pointerX <= right then
                Some TaWindowDrag.Move
            else
                None

    let sampleEvenly maximumCount (values: 'T array) =
        if maximumCount <= 0 || values.Length = 0 then
            [||]
        elif values.Length <= maximumCount then
            Array.copy values
        elif maximumCount = 1 then
            [| values[values.Length - 1] |]
        else
            [| for sampleIndex in 0 .. maximumCount - 1 do
                   let sourceIndex =
                       int (Math.Round(float sampleIndex * float (values.Length - 1) / float (maximumCount - 1)))
                   yield values[sourceIndex] |]

    let cursorIndexFromRatio visibleCount ratio =
        if visibleCount <= 0 then
            None
        else
            let boundedRatio = max 0.0 (min 1.0 ratio)
            Some(min (visibleCount - 1) (int (Math.Floor(boundedRatio * float visibleCount))))

    let slotCenter width visibleCount index =
        if visibleCount <= 0 then
            None
        else
            let boundedIndex = max 0 (min index (visibleCount - 1))
            Some(width / float visibleCount * (float boundedIndex + 0.5))

    let cursorIndexFromClientX visibleCount left width clientX =
        if width <= 0.0 then None
        else cursorIndexFromRatio visibleCount ((clientX - left) / width)

    let mainPlotAnchoredPanDelta visibleCount trackLeft trackWidth startClientX currentClientX =
        match
            cursorIndexFromClientX visibleCount trackLeft trackWidth startClientX,
            cursorIndexFromClientX visibleCount trackLeft trackWidth currentClientX
        with
        | Some startIndex, Some currentIndex -> startIndex - currentIndex
        | _ -> 0

    let tryMainPlotPanWindow referenceLength activeWindow delta =
        let bounded = clampWindow 1 Int32.MaxValue referenceLength activeWindow
        let requestedStart = bounded.StartIndex + delta
        let maximumStart = viewportMaximumStart referenceLength bounded
        if referenceLength <= 0 || bounded.Count <= 0 || delta = 0 || requestedStart < 0 || requestedStart > maximumStart then
            None
        else
            Some { bounded with StartIndex = requestedStart }

    let tryMainPlotRangeWindow minimumCount maximumCount referenceLength activeWindow trackWidth startX currentX =
        let left, width = mainPlotRangePreviewBounds trackWidth startX currentX
        let captured = clampWindow minimumCount maximumCount referenceLength activeWindow
        if referenceLength <= 0 || activeWindow.Count <= 0 || captured.Count <= 0 || width <= 0.0 then
            None
        elif currentX < startX then
            let pressedSlot = cursorIndexFromRatio captured.Count (startX / trackWidth) |> Option.defaultValue 0
            let restoredCount = min referenceLength maximumCount
            clampWindow minimumCount maximumCount referenceLength
                { StartIndex = captured.StartIndex + pressedSlot - restoredCount / 2
                  Count = restoredCount }
            |> Some
        else
            let startSlot = int (Math.Floor(left / trackWidth * float captured.Count))
            let endExclusive = int (Math.Ceiling((left + width) / trackWidth * float captured.Count))
            let selected =
                clampWindow minimumCount maximumCount captured.Count
                    { StartIndex = startSlot; Count = endExclusive - startSlot }
            Some { selected with StartIndex = captured.StartIndex + selected.StartIndex }

    let mainPlotPanBoundaryDirection referenceLength activeWindow delta =
        let bounded = clampWindow 1 Int32.MaxValue referenceLength activeWindow
        let requestedStart = bounded.StartIndex + delta
        let maximumStart = viewportMaximumStart referenceLength bounded
        if referenceLength <= 0 || bounded.Count <= 0 || delta = 0 then
            None
        elif requestedStart < 0 then
            Some TaCoverageDirection.Earlier
        elif requestedStart > maximumStart then
            Some TaCoverageDirection.Later
        else
            None

    let tryEventRangeIntent purpose (projection: TaLoadedCoverageProjection) targetWindow =
        TaLoadedCoverageCodec.tryWindowIntent
            None
            (Some projection.CoverageRevision)
            (projection.QueryGeneration + 1L)
            None
            targetWindow.Count
        |> Option.map (fun intent -> { intent with Purpose = purpose })

    let tryMainPlotEventRangeIntent projection targetWindow =
        tryEventRangeIntent TaCoverageWindowPurpose.MainPlotPan projection targetWindow

    let tryNavigatorEventRangeIntent projection targetWindow =
        tryEventRangeIntent TaCoverageWindowPurpose.NavigatorWindow projection targetWindow

    let tryNavigatorGestureEventRangeIntent drag activeCount maximumCount projection targetWindow =
        let moving = drag = TaWindowDrag.Move
        let count = if moving then activeCount else targetWindow.Count
        let purpose = if moving then TaCoverageWindowPurpose.NavigatorMove else TaCoverageWindowPurpose.NavigatorWindow
        tryEventRangeIntent purpose projection { targetWindow with Count = max 1 (min maximumCount count) }

    let tryRefreshQueuedEventRangeAction capturedIdentity (projection: TaLoadedCoverageProjection option) action =
        if capturedIdentity <> (projection |> Option.map _.CoverageIdentity) then
            None
        else
            match action with
            | SduiAction.VisibleRangeChanged(canvasId, range) ->
                match range.CoverageIntent, projection with
                | None, _ -> Some action
                | Some intent, Some current
                    when intent.RangeAuthority = TaCoverageRangeAuthority.ExplicitBounds
                         && intent.StartObservationOrdinal.IsNone
                         && intent.Direction.IsNone ->
                    let refreshed =
                        { intent with
                            ExpectedCoverageRevision = Some current.CoverageRevision
                            QueryGeneration = current.QueryGeneration + 1L }
                    Some(SduiAction.VisibleRangeChanged(canvasId, { range with CoverageIntent = Some refreshed }))
                | _ -> None
            | _ -> None

    let tryNavigatorAdjacentEventRangeIntent
        (direction: TaCoverageDirection)
        (observationCount: int)
        (projection: TaLoadedCoverageProjection) =
        let contractDirection =
            match direction with
            | TaCoverageDirection.Earlier -> PulseTrade.Comm.Spa.Dynamic.Contracts.TaCoverageDirection.Earlier
            | TaCoverageDirection.Later -> PulseTrade.Comm.Spa.Dynamic.Contracts.TaCoverageDirection.Later
        TaLoadedCoverageCodec.tryWindowIntent
            (Some contractDirection)
            (Some projection.CoverageRevision)
            (projection.QueryGeneration + 1L)
            None
            observationCount

    let requiresNavigatorAdjacentEventRangeMaterialization (projection: TaLoadedCoverageProjection) =
        projection.GlobalOverview
        |> Option.forall (fun overview -> overview.AxisRef <> projection.ActiveDetail.BaseAxisRef)

    let navigatorAdjacentObservationCounts maximumVisibleBars observationCount =
        let requestObservationCount =
            min DynamicRuntimeDefaults.MaximumVisibleRangeBasePoints (max 1 maximumVisibleBars)
        let viewportObservationCount = max 1 (min requestObservationCount observationCount)
        requestObservationCount, viewportObservationCount

    let navigatorActiveEdgeDelta direction referenceLength window =
        let bounded = clampWindow 1 Int32.MaxValue referenceLength window
        let target = if direction = TaCoverageDirection.Earlier then -bounded.Count else referenceLength
        target - bounded.StartIndex

    let requiresCrossAxisNavigatorEventRangeMaterialization projection =
        projection.GlobalOverview
        |> Option.exists (fun overview -> overview.AxisRef <> projection.ActiveDetail.BaseAxisRef)

    let tryCrossAxisNavigatorEventRangeIntent (_activeTimeline: string array) projection targetWindow =
        if requiresCrossAxisNavigatorEventRangeMaterialization projection then
            tryNavigatorEventRangeIntent projection targetWindow
        else
            None

    let eventRangeSettlementOwnsViewportScope
        viewportScopeChanged
        pendingMatchesDocument
        settlementConsumed
        settlementStillPending =
        viewportScopeChanged
        && pendingMatchesDocument
        && (settlementConsumed || settlementStillPending)

    let tryMainPlotWindowAtEventTime (timeline: string array) startEventTimeUtc observationCount =
        if observationCount <= 0 || observationCount > timeline.Length then None
        else
            tryUtcTimestamp startEventTimeUtc
            |> Option.bind (fun target ->
                timeline |> Array.tryFindIndex (fun candidate -> tryUtcTimestamp candidate = Some target))
            |> Option.bind (fun startIndex ->
                if startIndex + observationCount <= timeline.Length then
                    Some { StartIndex = startIndex; Count = observationCount }
                else None)

    let tryRebaseMainPlotWindow (capturedTimeline: string array) currentTimeline capturedWindow =
        if capturedWindow.StartIndex < 0 || capturedWindow.Count <= 0
           || capturedWindow.StartIndex + capturedWindow.Count > capturedTimeline.Length then None
        else
            tryMainPlotWindowAtEventTime currentTimeline capturedTimeline[capturedWindow.StartIndex] capturedWindow.Count

    let mainPlotEventRangeProjectionSettlement
        minimumVisibleBars
        maximumVisibleBars
        (timeline: string array)
        startEventTimeUtc
        observationCount
        (pendingQueryGeneration: int64)
        actionPending
        (projection: TaLoadedCoverageProjection) =
        if projection.QueryGeneration < pendingQueryGeneration then
            TaCoverageIntentProjectionSettlement.Await
        else
            match tryMainPlotWindowAtEventTime timeline startEventTimeUtc observationCount with
            | Some window
                when observationCount >= minimumVisibleBars
                     && observationCount <= maximumVisibleBars ->
                TaCoverageIntentProjectionSettlement.Reanchor window
            | _ when actionPending -> TaCoverageIntentProjectionSettlement.Await
            | _ -> TaCoverageIntentProjectionSettlement.Reject

    let navigatorEventRangeProjectionSettlement
        maximumVisibleBars
        referenceLength
        purpose
        observationCount
        pendingQueryGeneration
        actionPending
        (projection: TaLoadedCoverageProjection) =
        if projection.QueryGeneration < pendingQueryGeneration then TaCoverageIntentProjectionSettlement.Await
        else
            match tryCoverageActiveLocalWindow referenceLength projection with
            | Some window when window.Count <= maximumVisibleBars
                               && (purpose = TaCoverageWindowPurpose.NavigatorWindow || window.Count = observationCount) ->
                TaCoverageIntentProjectionSettlement.Reanchor window
            | _ when actionPending -> TaCoverageIntentProjectionSettlement.Await
            | _ -> TaCoverageIntentProjectionSettlement.Reject

    // Data completion releases the dispatch gate even when a newer local gesture
    // owns the viewport. A superseded reply must neither reanchor nor reject it.
    let eventRangeSettlementEffects intentGeneration latestIntentGeneration settlement =
        let current = intentGeneration = latestIntentGeneration
        match settlement with
        | TaCoverageIntentProjectionSettlement.Await -> false, None, false
        | TaCoverageIntentProjectionSettlement.Reanchor window ->
            true, (if current then Some window else None), false
        | TaCoverageIntentProjectionSettlement.Reject -> true, None, current

    let selectWindow window (values: 'T array) =
        if window.Count <= 0 || values.Length = 0 then [||]
        else
            let startIndex = max 0 (min window.StartIndex values.Length)
            values |> Array.skip startIndex |> Array.truncate window.Count

    let visibleEventRange (document: TaWorkspaceDocument) data window =
        match tryBaseRow document with
        | None -> None
        | Some(baseRowId, baseRow) ->
            let timeline = rowTimeline baseRow data
            let selected = selectWindow window timeline
            if selected.Length = 0 then None
            else
                let startTime = selected[0]
                let endIndex = window.StartIndex + selected.Length
                let endExclusive =
                    if endIndex < timeline.Length then Some timeline[endIndex]
                    else tryBasePointIntervalEnd baseRow data selected[selected.Length - 1]

                endExclusive
                |> Option.filter (fun value -> compare value startTime > 0)
                |> Option.map (fun value ->
                    { BaseRowId = baseRowId
                      StartEventTimeUtc = startTime
                      EndEventTimeExclusiveUtc = value })

    let visibleEventRangePreparedOnTimeline (document: TaWorkspaceDocument) prepared (timeline: string array) window =
        match tryBaseRow document with
        | None -> None
        | Some(baseRowId, baseRow) ->
            let selected = selectWindow window timeline
            if selected.Length = 0 then None
            else
                let startTime = selected[0]
                let endIndex = window.StartIndex + selected.Length
                let endExclusive =
                    if endIndex < timeline.Length then Some timeline[endIndex]
                    else tryBasePointIntervalEndPrepared baseRow prepared selected[selected.Length - 1]

                endExclusive
                |> Option.filter (fun value -> compare value startTime > 0)
                |> Option.map (fun value ->
                    { BaseRowId = baseRowId
                      StartEventTimeUtc = startTime
                      EndEventTimeExclusiveUtc = value })

    let visibleEventRangePrepared (document: TaWorkspaceDocument) prepared window =
        match tryBaseRow document with
        | None -> None
        | Some(_, baseRow) ->
            visibleEventRangePreparedOnTimeline document prepared (rowTimelinePrepared baseRow prepared) window

    let navigatorVisibleEventRangePrepared
        (document: TaWorkspaceDocument)
        prepared
        (projection: TaLoadedCoverageProjection)
        window =
        match tryBaseRow document with
        | None -> None
        | Some(_, baseRow) ->
            let activeTimeline = rowTimelinePrepared baseRow prepared
            let timeline = navigatorEventTimeline activeTimeline projection
            visibleEventRangePreparedOnTimeline document prepared timeline window

    let overviewVisibleEventRangePrepared
        (document: TaWorkspaceDocument)
        prepared
        (projection: TaLoadedCoverageProjection)
        window =
        match tryBaseRow document, tryOverviewTimeline projection with
        | Some(baseRowId, _), Some timeline when timeline.Length > 0 && window.Count > 0 ->
            let selected = clampWindow 1 Int32.MaxValue timeline.Length window
            let startKey = timeline[selected.StartIndex]
            let startTime = projection.OverviewAnchors[selected.StartIndex].EventTimeUtc
            let last = selected.StartIndex + selected.Count - 1
            let anchor = projection.OverviewAnchors[last]
            prepared.ResolvedAxes
            |> Map.tryFind projection.OverviewAxisRef
            |> Option.bind (fun axis -> Map.tryFind (float anchor.ObservationOrdinal) axis.Points)
            |> Option.filter (fun point -> tryUtcTimestamp (presentationTimestamp point) = tryUtcTimestamp anchor.EventTimeUtc)
            |> Option.bind (fun point ->
                tryUtcTimestamp point.IntervalEndUtc
                |> Option.filter (fun endKey -> compare endKey timeline[last] > 0 && compare endKey startKey > 0)
                |> Option.map (fun _ -> point.IntervalEndUtc))
            |> Option.map (fun endTime ->
                { BaseRowId = baseRowId; StartEventTimeUtc = startTime; EndEventTimeExclusiveUtc = endTime })
        | _ -> None

    let paddedRange fallbackLow fallbackHigh values =
        let mutable found = false
        let mutable low = fallbackLow
        let mutable high = fallbackHigh

        for value in values do
            if finiteNumber value then
                if found then
                    if value < low then low <- value
                    if value > high then high <- value
                else
                    found <- true
                    low <- value
                    high <- value

        if not found then fallbackLow, fallbackHigh
        elif low = high then low - 1.0, high + 1.0
        else
            let padding = max ((high - low) * 0.08) 0.0001
            low - padding, high + padding

    let paddedBoundsForCssPixels
        fallbackLow
        fallbackHigh
        viewBoxHeight
        plotHeight
        chartPixelHeight
        desiredCssPadding
        bounds
        =
        match bounds with
        | None -> fallbackLow, fallbackHigh
        | Some(low, high) when low = high -> low - 1.0, high + 1.0
        | Some(low, high) ->
            let effectiveViewBoxHeight = max 1.0 viewBoxHeight
            let effectivePlotHeight = max 1.0 plotHeight
            let effectiveChartPixelHeight = max 1.0 chartPixelHeight
            let requestedViewBoxPadding =
                max 0.0 desiredCssPadding * effectiveViewBoxHeight / effectiveChartPixelHeight
            let viewBoxPadding = min (effectivePlotHeight * 0.45) requestedViewBoxPadding
            let valueRange = high - low
            let denominator = max 0.0001 (effectivePlotHeight - 2.0 * viewBoxPadding)
            let valuePadding = max 0.0001 (valueRange * viewBoxPadding / denominator)
            low - valuePadding, high + valuePadding

    let rowYAxisBounds (row: TaRowSpec) =
        let bound key =
            row.Options |> Map.tryFind key
            |> Option.bind (function SduiValue.Number value when finiteNumber value -> Some value | _ -> None)
        let hasVisibleDerivedScalar =
            TaRowSpec.effectiveTraces row
            |> Array.exists (fun trace -> trace.Visible && Map.tryFind "derivedScalar" trace.Options = Some(SduiValue.Bool true))
        match bound "yStart", bound "yEnd" with
        | None, None when (row.Kind = TaRowKind.Dmi || row.Kind = TaRowKind.Adx) && not hasVisibleDerivedScalar -> Some 0.0, Some 100.0
        | authored -> authored

    let constrainYAxis (yStart, yEnd) (automaticLow, automaticHigh) =
        let span = max 1.0 (abs (automaticHigh - automaticLow))
        match yStart, yEnd with
        | Some low, Some high when low < high -> low, high
        | Some low, None -> low, max automaticHigh (low + span * 0.08)
        | None, Some high -> min automaticLow (high - span * 0.08), high
        | _ -> automaticLow, automaticHigh

    let normalize low high top height value =
        if low = high then top + height / 2.0
        else top + height - ((value - low) / (high - low)) * height

    let yAxisTickGeometry low high top plotHeight chartHeight ticks =
        ticks
        |> Array.map (fun value ->
            let pixelY = normalize low high top plotHeight value
            value, pixelY, pixelY * 100.0 / chartHeight)

    let timeLabels (timestamps: string array) =
        if timestamps.Length = 0 then [||]
        elif timestamps.Length = 1 then [| 0, timestamps[0] |]
        else
            [| 0; timestamps.Length / 2; timestamps.Length - 1 |]
            |> Array.distinct
            |> Array.map (fun index -> index, timestamps[index])

    let adaptiveTimeLabels minimumSpacing width (timestamps: string array) =
        if timestamps.Length = 0 then
            [||]
        elif timestamps.Length = 1 then
            [| 0, timestamps[0] |]
        else
            let spacing = max 48.0 minimumSpacing
            let targetCount = max 2 (min 16 (int (Math.Floor(max spacing width / spacing))))
            let count = min timestamps.Length targetCount
            [| for tickIndex in 0 .. count - 1 do
                   let sourceIndex =
                       int (Math.Round(float tickIndex * float (timestamps.Length - 1) / float (count - 1)))
                   yield sourceIndex, timestamps[sourceIndex] |]
            |> Array.distinctBy fst

    type ResidentCalendarTick =
        { Position: float
          CanonicalUtc: string
          Label: string
          IsMajor: bool }

    type TradingSessionAxisTick =
        { Position: float
          CanonicalUtc: string
          Label: string
          IsMajor: bool
          IsSessionStart: bool }

    let overviewCanonicalUtc (value: string) =
        if not(String.IsNullOrWhiteSpace value) && value.Length >= 19
           && (value.Length = 19 || (value[19] = '.' && value.Substring(20) |> Seq.forall Char.IsDigit)) then value + "Z"
        else value

    let calendarDate (parts: TaDisplayTimeFormatter.UtcParts) =
        // Field-only calendar arithmetic: never ask the OS/browser to convert zones.
        DateTime(parts.Year, parts.Month, parts.Day, parts.Hour, parts.Minute, parts.Second)

    let residentCalendarScale (timestamps: string array) =
        let steps =
            timestamps |> Array.choose (overviewCanonicalUtc >> TaDisplayTimeFormatter.tryParseCanonicalUtc >> Option.map calendarDate)
            |> Array.pairwise
            |> Array.choose (fun (left, right) ->
                let minutes = (right - left).TotalMinutes
                if minutes > 0.0 then Some minutes else None)
        if steps.Length = 0 then 60.0 else Array.min steps

    let residentCalendarGrid scaleMinutes zone (timestamps: string array) =
        let parsed =
            timestamps |> Array.mapi (fun index timestamp ->
                let canonical = overviewCanonicalUtc timestamp
                match TaDisplayTimeFormatter.tryParseCanonicalUtc canonical, TaDisplayTimeFormatter.tryFormat zone canonical with
                | Some utc, Some local ->
                    let localCanonical = local.DateText + "T" + local.ClockText.Substring(0, 8) + "Z"
                    TaDisplayTimeFormatter.tryParseCanonicalUtc localCanonical
                    |> Option.map (fun localParts -> index, calendarDate utc, calendarDate localParts)
                | _ -> None) |> Array.choose id
        let ticks = ResizeArray<ResidentCalendarTick>()
        let monthly = scaleMinutes > 60.0
        let hourStep = if scaleMinutes <= 5.0 then 4 else 8
        let sampledGaps =
            parsed |> Array.pairwise
            |> Array.choose (fun ((_, left, _), (_, right, _)) ->
                let gap = (right - left).TotalMinutes
                if gap > 0.0 then Some gap else None)
            |> Array.sort
        let sampledStride = if sampledGaps.Length = 0 then scaleMinutes else sampledGaps[sampledGaps.Length / 2]
        let weekOfMonth (date: DateTime) =
            let first = DateTime(date.Year, date.Month, 1, 0, 0, 0)
            let mondayOffset = (int first.DayOfWeek + 6) % 7
            1 + (date.Day - 1 + mondayOffset) / 7
        let add position canonical label isMajor =
            ticks.Add { Position = position; CanonicalUtc = canonical; Label = label; IsMajor = isMajor }
        let labelAt position (utc: DateTime) (local: DateTime) first =
            let canonical = utc.ToString("yyyy-MM-ddTHH:mm:ssZ")
            let major = first || (local.Hour = 0 && (not monthly || local.Day = 1))
            if major then add position canonical (local.ToString("yyyyMMdd")) true
            if monthly then
                if first || local.Day = 1 || local.DayOfWeek = DayOfWeek.Monday then
                    add position canonical ("w" + string (weekOfMonth local)) false
            elif local.Minute = 0 && local.Hour % hourStep = 0 then
                add position canonical (local.ToString("HH")) false
        if parsed.Length > 0 then
            let firstIndex, firstUtc, firstLocal = parsed[0]
            let denominator = float (max 1 (timestamps.Length - 1))
            labelAt (float firstIndex / denominator) firstUtc firstLocal true
            for index in 1 .. parsed.Length - 1 do
                let previousIndex, previousUtc, previousLocal = parsed[index - 1]
                let currentIndex, currentUtc, currentLocal = parsed[index]
                let gap = (currentUtc - previousUtc).TotalMinutes
                // Interpolate calendar boundaries within sampled spans, never invent bars.
                // Long market closures have no hourly ticks; resume at the next observed day.
                if not monthly && gap > max 360.0 (sampledStride * 3.0) then
                    if currentLocal.Date <> previousLocal.Date then
                        labelAt (float currentIndex / denominator) currentUtc currentLocal true
                elif currentLocal > previousLocal then
                    let mutable boundary =
                        if monthly then previousLocal.Date.AddDays 1.0
                        else DateTime(previousLocal.Year, previousLocal.Month, previousLocal.Day, previousLocal.Hour, 0, 0).AddHours 1.0
                    while boundary <= currentLocal do
                        let fraction = (boundary - previousLocal).TotalMinutes / (currentLocal - previousLocal).TotalMinutes
                        let position = (float previousIndex + float (currentIndex - previousIndex) * fraction) / denominator
                        let utc = previousUtc.AddMinutes(gap * fraction)
                        labelAt position utc boundary false
                        boundary <- if monthly then boundary.AddDays 1.0 else boundary.AddHours 1.0
        ticks.ToArray()

    let rowCalendarScalePrepared row prepared =
        rowTemporalMetadataPrepared row prepared
        |> Array.tryPick (fun value ->
            let key = value.ScaleKey.ToUpper()
            if key.EndsWith "K" then
                match Int32.TryParse(key.Substring(0, key.Length - 1)) with
                | true, scale when scale > 0 -> Some(float scale)
                | _ -> None
            else None)
        |> Option.defaultWith (fun () -> rowTimelinePrepared row prepared |> residentCalendarScale)

    let tradingSessionAxisGridWithHourStep isMainPlot scaleMinutes hourStep zone (timestamps: string array) (tradingDates: string option array) =
        let ticks = ResizeArray<TradingSessionAxisTick>()
        let monthly = scaleMinutes > 60.0
        let fineScale = scaleMinutes <= 5.0
        let weekOfMonth (date: DateTime) =
            let first = DateTime(date.Year, date.Month, 1, 0, 0, 0)
            1 + (date.Day - 1 + (int first.DayOfWeek + 6) % 7) / 7
        let mutable previousTradingDay: DateTime option = None
        for index in 0 .. timestamps.Length - 1 do
            let canonical = overviewCanonicalUtc timestamps[index]
            // Both SVG plots place observations at slot centres, not index/(count-1).
            let position = (float index + 0.5) / float timestamps.Length
            let add label isMajor isSessionStart =
                ticks.Add { Position = position; CanonicalUtc = canonical; Label = label; IsMajor = isMajor; IsSessionStart = isSessionStart }
            let tradingDay =
                if index >= tradingDates.Length || (TaDisplayTimeFormatter.tryParseCanonicalUtc canonical |> Option.isNone) then None
                else
                    tradingDates[index]
                    |> Option.bind (fun date ->
                        if date.Length <> 8 then None
                        else
                            date.Substring(0, 4) + "-" + date.Substring(4, 2) + "-" + date.Substring(6, 2) + "T00:00:00Z"
                            |> TaDisplayTimeFormatter.tryParseCanonicalUtc
                            |> Option.map calendarDate)
            let sessionStart =
                tradingDay.IsSome
                && (TaDisplayTimeFormatter.tryFormat SduiDisplayTimeZone.AmericaNewYork canonical
                    |> Option.exists (fun local -> local.ClockText.StartsWith "18:00:00"))
            match tradingDay with
            | Some date ->
                let changedDay = previousTradingDay |> Option.forall (fun previous -> previous.Date <> date.Date)
                let changedMonth = previousTradingDay |> Option.forall (fun previous -> previous.Year <> date.Year || previous.Month <> date.Month)
                // Show the authoritative date at the first visible observation and on
                // day changes, even when a sparse source has no ET 18:00 observation.
                // Only an actual opening observation receives the yellow opening hour.
                if (monthly && changedMonth) || (not monthly && changedDay) then
                    add (date.ToString("yyyyMMdd")) true sessionStart
                if monthly && (changedMonth || (previousTradingDay |> Option.forall (fun previous -> weekOfMonth previous <> weekOfMonth date))) then
                    add ("w" + string (weekOfMonth date)) false false
                previousTradingDay <- Some date
            | None -> () // No trading-day authority: do not invent a date from UTC or a display zone.
            if not monthly then
                match TaDisplayTimeFormatter.tryFormat zone canonical with
                | Some local ->
                    let clock = local.ClockText.Substring(0, 8)
                    match Int32.TryParse(clock.Substring(0, 2)), Int32.TryParse(clock.Substring(3, 2)) with
                    | (true, hour), (true, 0) when clock.Substring(6, 2) = "00" ->
                        let openingLabel = sessionStart && (isMainPlot || not fineScale)
                        let regularLabel = hour % (max 1 hourStep) = 0 && (isMainPlot || fineScale)
                        let shortTick = openingLabel || regularLabel || (isMainPlot && fineScale)
                        if shortTick then
                            add (if openingLabel || regularLabel then clock.Substring(0, 2) else "") false openingLabel
                    | _ -> ()
                | None -> ()
        ticks.ToArray()

    let tradingSessionAxisGrid isMainPlot scaleMinutes zone timestamps tradingDates =
        tradingSessionAxisGridWithHourStep isMainPlot scaleMinutes (if scaleMinutes <= 5.0 then 4 else 8) zone timestamps tradingDates

    let mainTradingTimeAxisGrid plotWidth scaleMinutes zone (timestamps: string array) tradingDates =
        // Only the main plot adapts. Its positions use actual observation slots, so
        // weekends and session gaps must not dilute the apparent on-screen density.
        let hourly = tradingSessionAxisGridWithHourStep true scaleMinutes 1 zone timestamps tradingDates
        let hourTicks = hourly |> Array.filter (fun tick -> not tick.IsMajor)
        let width = if Double.IsNaN plotWidth || Double.IsInfinity plotWidth then 1.0 else max 1.0 plotWidth
        let spacings =
            hourTicks |> Array.pairwise
            |> Array.map (fun (left, right) -> (right.Position - left.Position) * width)
            |> Array.filter (fun spacing -> spacing > 0.0)
            |> Array.sort
        let pixelsPerHour =
            if spacings.Length > 0 then spacings[spacings.Length / 2]
            else width * 60.0 / (max 1.0 (residentCalendarScale timestamps) * float (max 1 timestamps.Length))
        let hourStep = [| 1; 2; 4; 8 |] |> Array.tryFind (fun step -> float step * pixelsPerHour >= 32.0) |> Option.defaultValue 8
        let hourOf (tick: TradingSessionAxisTick) =
            match Int32.TryParse tick.Label with
            | true, hour -> Some hour
            | _ -> None
        let ticks =
            hourly |> Array.choose (fun tick ->
                if tick.IsMajor || tick.IsSessionStart then Some tick
                elif hourOf tick |> Option.exists (fun hour -> hour % hourStep = 0) then Some tick
                elif scaleMinutes <= 5.0 then Some { tick with Label = "" }
                else None)
        let guides =
            if hourStep > 4 then [||]
            else hourTicks |> Array.filter (fun tick -> hourOf tick |> Option.exists (fun hour -> hour % 4 = 0))
        let labelled = ticks |> Array.filter (fun tick -> not tick.IsMajor && tick.Label<>"")
        if hourStep=1 && labelled.Length<3 && timestamps.Length>1 && width>=104.0 then
            let observed =
                timestamps |> Array.mapi (fun index timestamp ->
                    let canonical = overviewCanonicalUtc timestamp
                    TaDisplayTimeFormatter.tryFormat zone canonical
                    |> Option.bind (fun local ->
                        let clock = local.ClockText
                        match Int32.TryParse(clock.Substring(0,2)), Int32.TryParse(clock.Substring(3,2)) with
                        | (true,hour),(true,minute) when clock.Substring(6,2)="00" ->
                            Some(hour*60+minute,
                                 { Position=(float index+0.5)/float timestamps.Length; CanonicalUtc=canonical
                                   Label=clock.Substring(0,5); IsMajor=false; IsSessionStart=false })
                        | _ -> None))
                |> Array.choose id
            let fitting =
                [|1;2;5;10;15;30|] |> Array.tryPick (fun minutes ->
                    let candidates = observed |> Array.choose (fun (minute,tick) -> if minute % minutes=0 then Some tick else None)
                    if candidates.Length>=2 && (candidates |> Array.pairwise |> Array.forall (fun (a,b) -> (b.Position-a.Position)*width>=52.0)) then Some candidates
                    else None)
            let minuteTicks =
                fitting |> Option.defaultWith (fun () ->
                    // Sparse observations need no manufactured minute boundary.
                    let selected = ResizeArray<TradingSessionAxisTick>()
                    for _,tick in observed do
                        if selected.Count=0 || (tick.Position-selected[selected.Count-1].Position)*width>=52.0 then selected.Add tick
                    selected.ToArray())
            let minuteByTime = minuteTicks |> Array.map (fun tick -> tick.CanonicalUtc,tick) |> Map.ofArray
            let existing = ticks |> Array.filter (fun tick -> not tick.IsMajor) |> Array.map _.CanonicalUtc |> Set.ofArray
            let retained =
                ticks |> Array.map (fun tick ->
                    if tick.IsMajor || tick.IsSessionStart then tick
                    else Map.tryFind tick.CanonicalUtc minuteByTime |> Option.defaultValue {tick with Label=""})
            let additional = minuteTicks |> Array.filter (fun tick -> not(Set.contains tick.CanonicalUtc existing))
            hourStep, (Array.append retained additional |> Array.sortBy _.Position), guides
        elif labelled.Length>0 then hourStep, ticks, guides
        else
            // A very narrow view can contain no whole hour (for example 01:31–01:45).
            // Label an observed timestamp; do not invent a boundary or market point.
            let fallback =
                timestamps |> Array.mapi (fun index timestamp ->
                    let canonical = overviewCanonicalUtc timestamp
                    TaDisplayTimeFormatter.tryFormat zone canonical
                    |> Option.map (fun local ->
                        { Position = (float index + 0.5) / float timestamps.Length
                          CanonicalUtc = canonical; Label = local.ClockText.Substring(0,5)
                          IsMajor = false; IsSessionStart = false }))
                |> Array.tryPick id
            hourStep, (match fallback with Some tick -> Array.append ticks [| tick |] | None -> ticks), guides

    let residentTimeAxisForCoveragePrepared document prepared (projection: TaLoadedCoverageProjection option) =
        let referenceTimeline = referenceTimelineForDocumentPrepared document prepared
        let overviewTimeline =
            projection |> Option.bind (fun coverage ->
                tryOverviewTimeline coverage
                |> Option.filter (Array.isEmpty >> not)
                |> Option.map (fun _ -> coverage.OverviewAnchors |> Array.map _.EventTimeUtc))
            |> Option.defaultValue referenceTimeline
        let scale = residentCalendarScale referenceTimeline
        let dates = referenceTradingDatesForTimelinePrepared document overviewTimeline prepared
        scale, (fun zone -> tradingSessionAxisGrid false scale zone overviewTimeline dates)

    let residentTradingCalendarGrid scaleMinutes zone timestamps tradingDates =
        tradingSessionAxisGrid false scaleMinutes zone timestamps tradingDates
        |> Array.map (fun tick ->
            { ResidentCalendarTick.Position = tick.Position
              CanonicalUtc = tick.CanonicalUtc
              Label = tick.Label
              IsMajor = tick.IsMajor })

    let residentCalendarTicks zone (timestamps: string array) =
        // Overview timelines are UTC; some durable producers omit the trailing Z.
        let parsed =
            timestamps |> Array.mapi (fun index value ->
                let canonical =
                    if not(String.IsNullOrWhiteSpace value) && value.Length >= 19
                       && not(value.EndsWith("Z")) && not(value.EndsWith("+00:00"))
                       && (value.Length = 19 || (value[19] = '.' && value.Substring(20) |> Seq.forall Char.IsDigit)) then value + "Z"
                    else value
                TaDisplayTimeFormatter.tryParseCanonicalUtc canonical
                |> Option.bind (fun utc ->
                    TaDisplayTimeFormatter.tryFormat zone canonical
                    |> Option.map (fun local -> index, utc, local))) |> Array.choose id
        let intradayMinutes =
            parsed |> Array.pairwise |> Array.choose (fun ((_, left, _), (_, right, _)) ->
                let minutes = (right.Hour-left.Hour)*60 + right.Minute-left.Minute
                if left.Year=right.Year && left.Month=right.Month && left.Day=right.Day && minutes>0 then Some minutes else None)
        let hourly = intradayMinutes.Length>0 && Array.min intradayMinutes <= 5
        let mutable previousDate = ""
        let mutable previousHour = ""
        let ticks =
            parsed |> Array.choose (fun (index, _, local) ->
                let date = local.DateText
                let hour = local.ClockText.Substring(0,2)
                let dateChanged = date <> previousDate
                let hourChanged = dateChanged || hour <> previousHour
                previousDate <- date
                previousHour <- hour
                if dateChanged || (hourly && hourChanged) then
                    let dateLabel = date.Replace("-", "")
                    Some(index, (if hourly then dateLabel.Substring(4) else dateLabel), hour, dateChanged)
                else None)
        hourly, ticks

    let globalCalendarTicks minimumSpacing width (anchors: TaOverviewAnchor array) =
        let seenYears = HashSet<int>()
        let seenQuarterMonths = HashSet<int * int>()
        let candidates = ResizeArray<TaGlobalCalendarTick>()

        for index, anchor in anchors |> Array.indexed do
            let value = anchor.EventTimeUtc
            if not (String.IsNullOrWhiteSpace value) && value.Length >= 10 && value[4] = '-' && value[7] = '-' then
                match Int32.TryParse(value.Substring(0, 4)), Int32.TryParse(value.Substring(5, 2)) with
                | (true, year), (true, month) when month >= 1 && month <= 12 ->
                    let isQuarterMonth = month = 3 || month = 6 || month = 9 || month = 12
                    let isFirstQuarterAnchor = isQuarterMonth && seenQuarterMonths.Add((year, month))
                    let isFirstYearAnchor = seenYears.Add(year)
                    if isFirstYearAnchor then
                        candidates.Add
                            { AnchorIndex = index
                              EventTimeUtc = value
                              Label = value.Substring(0, 4) + "年"
                              IsYearBoundary = true
                              Lane = 0 }
                    if isFirstQuarterAnchor then
                        candidates.Add
                            { AnchorIndex = index
                              EventTimeUtc = value
                              Label = value.Substring(5, 2) + "月"
                              IsYearBoundary = false
                              Lane = 0 }
                | _ -> ()

        let availableWidth = max 1.0 width
        let position tick =
            if anchors.Length <= 1 then availableWidth / 2.0
            else float tick.AnchorIndex / float (anchors.Length - 1) * availableWidth
        let assignLanes startLane isYearBoundary =
            let spacing = max (if isYearBoundary then 40.0 else 28.0) minimumSpacing
            let lastPositions = ResizeArray<float>()
            let assigned =
                candidates
                |> Seq.filter (fun candidate -> candidate.IsYearBoundary = isYearBoundary)
                |> Seq.map (fun candidate ->
                    let candidatePosition = position candidate
                    let mutable laneIndex = 0
                    while laneIndex < lastPositions.Count && candidatePosition - lastPositions[laneIndex] < spacing do
                        laneIndex <- laneIndex + 1
                    if laneIndex = lastPositions.Count then
                        lastPositions.Add(candidatePosition)
                    else
                        lastPositions[laneIndex] <- candidatePosition
                    { candidate with Lane = startLane + laneIndex })
                |> Seq.toArray
            assigned, lastPositions.Count

        let yearTicks, yearLaneCount = assignLanes 0 true
        let quarterTicks, _ = assignLanes yearLaneCount false

        Array.append yearTicks quarterTicks
        |> Array.sortBy (fun tick -> tick.AnchorIndex, if tick.IsYearBoundary then 0 else 1)

    let coverageExtended direction (oldTimeline: string array) (newTimeline: string array) =
        if oldTimeline.Length = 0 || newTimeline.Length <= oldTimeline.Length then
            false
        else
            match direction with
            | TaCoverageDirection.Earlier ->
                newTimeline |> Array.tryFindIndex ((=) oldTimeline[0]) |> Option.exists (fun index -> index > 0)
            | TaCoverageDirection.Later ->
                newTimeline
                |> Array.tryFindIndex ((=) oldTimeline[oldTimeline.Length - 1])
                |> Option.exists (fun index -> index < newTimeline.Length - 1)

    let tryReanchorWindow minimumCount maximumCount delta (oldTimeline: string array) (newTimeline: string array) oldWindow =
        let requestedStart = oldWindow.StartIndex + delta
        let oldBounded =
            clampWindow minimumCount maximumCount oldTimeline.Length { oldWindow with StartIndex = requestedStart }
        let remainingDelta = requestedStart - oldBounded.StartIndex
        oldTimeline
        |> Array.tryItem oldBounded.StartIndex
        |> Option.bind (fun anchor -> newTimeline |> Array.tryFindIndex ((=) anchor))
        |> Option.map (fun anchorIndex ->
            clampWindow
                minimumCount
                maximumCount
                newTimeline.Length
                { StartIndex = anchorIndex + remainingDelta
                  Count = oldBounded.Count })

    let navigatorAdjacentProjectionSettlement minimumCount maximumCount delta oldTimeline newTimeline oldWindow pendingGeneration actionPending (projection: TaLoadedCoverageProjection) =
        if projection.QueryGeneration < pendingGeneration then
            TaCoverageIntentProjectionSettlement.Await
        else
            match tryReanchorWindow minimumCount maximumCount delta oldTimeline newTimeline oldWindow with
            | Some window -> TaCoverageIntentProjectionSettlement.Reanchor window
            | None when actionPending -> TaCoverageIntentProjectionSettlement.Await
            | None -> TaCoverageIntentProjectionSettlement.Reject

    let tryAdjacentCoverageRange direction maximumBasePoints (document: TaWorkspaceDocument) prepared =
        document.BaseRowId
        |> Option.bind (fun baseRowId ->
            document.Rows
            |> Array.tryFind (fun row -> row.RowId = baseRowId)
            |> Option.bind (fun baseRow ->
                let timeline = referenceTimelineForDocumentPrepared document prepared
                let query = queryDraft document.DefaultView
                let providerHistoricalOpenEarlier =
                    String.IsNullOrWhiteSpace query.FromUtc
                    || tryUtcTimestamp query.FromUtc = Some "1970-01-01T00:00:00.0000000"
                let candidate =
                    match direction, Array.tryHead timeline, Array.tryLast timeline with
                    | TaCoverageDirection.Earlier, Some loadedFirst, _ when providerHistoricalOpenEarlier ->
                        Some(loadedFirst, loadedFirst, true)
                    | TaCoverageDirection.Earlier, Some loadedFirst, _ ->
                        Some(query.FromUtc, loadedFirst, false)
                    | TaCoverageDirection.Later, _, Some loadedLast ->
                        match tryBasePointIntervalEndPrepared baseRow prepared loadedLast with
                        | Some loadedEnd -> Some(loadedEnd, query.ToUtcExclusive, false)
                        | _ -> None
                    | _ -> None

                candidate
                |> Option.bind (fun (startUtc, endUtc, providerOpenEarlier) ->
                    match tryUtcTimestamp startUtc, tryUtcTimestamp endUtc with
                    | Some normalizedStart, Some normalizedEnd
                        when normalizedStart.CompareTo(normalizedEnd) < 0
                             || (providerOpenEarlier && normalizedStart = normalizedEnd) ->
                        Some
                            { BaseRowId = baseRowId
                              StartEventTimeUtc = startUtc
                              EndEventTimeExclusiveUtc = endUtc
                              MaximumBasePoints = max 1 maximumBasePoints
                              CoverageIntent =
                                  if providerOpenEarlier then
                                      TaLoadedCoverageCodec.tryProviderOpenEarlierWindowIntent None 0L (max 1 maximumBasePoints)
                                  else
                                      None }
                    | _ -> None)))

    let arePreparedRowsReady expectedRowCount readyRowCount =
        expectedRowCount >= 0 && readyRowCount = expectedRowCount

    let cursorSnapshotForRows (document: TaWorkspaceDocument) (visibleRows: TaRowSpec array) data window cursorIndex =
        let timeline = referenceTimelineForDocument document data
        let referenceLength = timeline.Length
        let effectiveWindow = clampWindow 1 Int32.MaxValue referenceLength window
        let visibleTimestamps = selectWindow effectiveWindow timeline

        if visibleTimestamps.Length = 0 then None
        else
            let index = max 0 (min cursorIndex (visibleTimestamps.Length - 1))
            let timestamp = visibleTimestamps[index]
            let values =
                visibleRows
                |> Array.collect (fun row ->
                    let isBaseRow = document.BaseRowId = Some row.RowId
                    effectiveTraces row
                    |> Array.filter _.Visible
                    |> Array.choose (fun trace ->
                        let label = if String.IsNullOrWhiteSpace trace.Label then trace.TraceId else trace.Label
                        match trace.Kind with
                        | TaTraceKind.Candlestick
                        | TaTraceKind.Volume ->
                            candleSeriesForTrace trace data
                            |> candleCursorValue label trace.Kind isBaseRow timestamp
                            |> Option.map (fun value -> timestamp, value)
                        | TaTraceKind.Line
                        | TaTraceKind.Histogram ->
                            lineSeries trace.DataRef data
                            |> lineCursorValue label isBaseRow timestamp
                            |> Option.map (fun value -> timestamp, value)
                        | TaTraceKind.Marker
                        | TaTraceKind.OverviewStripe -> None))

            Some
                { VisibleIndex = index
                  Timestamp = timestamp
                  Values = values |> Array.map snd }

    let cursorSnapshot (document: TaWorkspaceDocument) data window cursorIndex =
        cursorSnapshotForRows document (document.Rows |> Array.filter _.Visible) data window cursorIndex

    let freshnessFromStatus status =
        let kind = objectText "freshness" status |> Option.defaultValue "unavailable" |> fun value -> value.ToLower()
        let lag = objectNumber "lagSeconds" status |> Option.defaultValue 0.0 |> TimeSpan.FromSeconds
        let reason = objectText "reasonCode" status |> Option.defaultValue kind

        match kind with
        | "live" -> TaFreshness.Live
        | "delayed" -> TaFreshness.Delayed lag
        | "stale" -> TaFreshness.Stale(lag, reason)
        | "backfill" -> TaFreshness.Backfill reason
        | _ -> TaFreshness.Unavailable reason

    let statusPresentation statusRef (state: RuntimeState) =
        let status =
            state.Data
            |> Map.tryFind statusRef
            |> Option.bind tryObject
            |> Option.defaultValue Map.empty
        let freshness = freshnessFromStatus status
        let label = objectText "label" status |> Option.defaultValue (string freshness)

        { Freshness = freshness
          Label = label
          Watermark = objectText "watermarkUtc" status
          Quality = objectText "quality" status
          Error = state.LastError |> Option.map (fun error -> error.ReasonCode + ": " + error.Message) }

    let rec fallbackInputs path kind =
        match kind with
        | EditorValueKind.Text -> [| { Path = path; Value = EditorScalarValue.Text "" } |]
        | EditorValueKind.Integer(minimum, _) -> [| { Path = path; Value = EditorScalarValue.Number(float (defaultArg minimum 0L)) } |]
        | EditorValueKind.Decimal(minimum, _) -> [| { Path = path; Value = EditorScalarValue.Number(defaultArg minimum 0.0) } |]
        | EditorValueKind.Boolean -> [| { Path = path; Value = EditorScalarValue.Bool false } |]
        | EditorValueKind.Choice choices ->
            choices
            |> Array.tryHead
            |> Option.bind (fun choice ->
                match choice.Value with
                | SduiValue.Text value -> Some(EditorScalarValue.Text value)
                | SduiValue.Number value -> Some(EditorScalarValue.Number value)
                | SduiValue.Bool value -> Some(EditorScalarValue.Bool value)
                | _ -> None)
            |> Option.map (fun value -> [| { Path = path; Value = value } |])
            |> Option.defaultValue [||]
        | EditorValueKind.Scale scaleKeys ->
            scaleKeys
            |> Array.tryHead
            |> Option.map (fun value -> [| { Path = path; Value = EditorScalarValue.Text value } |])
            |> Option.defaultValue [||]
        | EditorValueKind.List(itemKind, minimum, _) ->
            Array.init (defaultArg minimum 0) (fun index -> fallbackInputs ($"{path}[{index}]") itemKind)
            |> Array.concat
        | EditorValueKind.Group fields ->
            fields
            |> Array.collect (fun field ->
                let childPath = $"{path}.{field.Key}"
                match field.DefaultValue with
                | Some value -> flattenEditorValue childPath field.Kind value
                | None -> fallbackInputs childPath field.Kind)

    and flattenEditorValue path kind value =
        match kind, value with
        | EditorValueKind.Group fields, SduiValue.Object values ->
            fields
            |> Array.collect (fun field ->
                match Map.tryFind field.Key values with
                | Some child -> flattenEditorValue ($"{path}.{field.Key}") field.Kind child
                | None -> [||])
        | EditorValueKind.List(itemKind, _, _), SduiValue.Array values ->
            values
            |> Array.indexed
            |> Array.collect (fun (index, item) -> flattenEditorValue ($"{path}[{index}]") itemKind item)
        | _, SduiValue.Text value -> [| { Path = path; Value = EditorScalarValue.Text value } |]
        | _, SduiValue.Number value -> [| { Path = path; Value = EditorScalarValue.Number value } |]
        | _, SduiValue.Bool value -> [| { Path = path; Value = EditorScalarValue.Bool value } |]
        | _ -> [||]

    let initialEditorInputs (schema: DynamicTemplateSchema) =
        schema.Fields
        |> Array.collect (fun field ->
            match field.DefaultValue with
            | Some value -> flattenEditorValue field.Key field.Kind value
            | None -> fallbackInputs field.Key field.Kind)

    let setEditorInput input values =
        values
        |> Array.filter (fun current -> current.Path <> input.Path)
        |> Array.append [| input |]
        |> Array.sortBy _.Path

    let tryEditorInput path values =
        values |> Array.tryFind (fun value -> value.Path = path) |> Option.map _.Value

    let tryListIndex listPath (path: string) =
        let prefix = listPath + "["
        if isNull path || not (path.StartsWith(prefix)) then None
        else
            let closeIndex = path.IndexOf(']', prefix.Length)
            if closeIndex < prefix.Length then None
            else
                match Int32.TryParse(path.Substring(prefix.Length, closeIndex - prefix.Length)) with
                | true, index when index >= 0 -> Some index
                | _ -> None

    let listIndexes listPath values =
        values
        |> Array.choose (fun value -> tryListIndex listPath value.Path)
        |> Array.distinct
        |> Array.sort

    let replaceListIndex listPath oldIndex newIndex (path: string) =
        let oldPrefix = $"{listPath}[{oldIndex}]"
        if path.StartsWith(oldPrefix) then
            $"{listPath}[{newIndex}]" + path.Substring(oldPrefix.Length)
        else
            path

    let addListItem listPath itemKind values =
        let nextIndex =
            match listIndexes listPath values |> Array.tryLast with
            | Some index -> index + 1
            | None -> 0
        Array.append values (fallbackInputs ($"{listPath}[{nextIndex}]") itemKind)
        |> Array.sortBy _.Path

    let removeListItem listPath index values =
        values
        |> Array.choose (fun value ->
            match tryListIndex listPath value.Path with
            | Some current when current = index -> None
            | Some current when current > index ->
                Some { value with Path = replaceListIndex listPath current (current - 1) value.Path }
            | _ -> Some value)
        |> Array.sortBy _.Path

    let moveListItem listPath fromIndex toIndex values =
        values
        |> Array.map (fun value ->
            match tryListIndex listPath value.Path with
            | Some current when current = fromIndex -> { value with Path = replaceListIndex listPath fromIndex toIndex value.Path }
            | Some current when current = toIndex -> { value with Path = replaceListIndex listPath toIndex fromIndex value.Path }
            | _ -> value)
        |> Array.sortBy _.Path

    let editorScalarText = function
        | EditorScalarValue.Text value -> value
        | EditorScalarValue.Number value -> fixedNumber value
        | EditorScalarValue.Bool value -> if value then "true" else "false"

    let editorScalarEqualsSdui scalar value =
        match scalar, value with
        | EditorScalarValue.Text left, SduiValue.Text right -> left = right
        | EditorScalarValue.Number left, SduiValue.Number right -> left = right
        | EditorScalarValue.Bool left, SduiValue.Bool right -> left = right
        | _ -> false

    let rec editorSubmissionErrors path required kind values =
        let missing () =
            if required then [| path + " is required." |] else [||]

        match kind with
        | EditorValueKind.Group fields ->
            fields
            |> Array.collect (fun field -> editorSubmissionErrors ($"{path}.{field.Key}") field.Required field.Kind values)
        | EditorValueKind.List(itemKind, minimum, maximum) ->
            let indexes = listIndexes path values
            [| match minimum with
               | Some count when indexes.Length < count -> yield $"{path} requires at least {count} item(s)."
               | _ -> ()
               match maximum with
               | Some count when indexes.Length > count -> yield $"{path} allows at most {count} item(s)."
               | _ -> ()
               for index in indexes do
                   yield! editorSubmissionErrors ($"{path}[{index}]") true itemKind values |]
        | _ ->
            match tryEditorInput path values with
            | None -> missing ()
            | Some scalar ->
                match kind, scalar with
                | EditorValueKind.Text, EditorScalarValue.Text value when required && String.IsNullOrWhiteSpace value -> missing ()
                | EditorValueKind.Text, EditorScalarValue.Text _
                | EditorValueKind.Boolean, EditorScalarValue.Bool _ -> [||]
                | EditorValueKind.Integer(minimum, maximum), EditorScalarValue.Number value ->
                    [| if Double.IsNaN value || Double.IsInfinity value || Math.Truncate value <> value then yield path + " must be an integer."
                       match minimum with Some lower when value < float lower -> yield path + " is below its minimum." | _ -> ()
                       match maximum with Some upper when value > float upper -> yield path + " exceeds its maximum." | _ -> () |]
                | EditorValueKind.Decimal(minimum, maximum), EditorScalarValue.Number value ->
                    [| if Double.IsNaN value || Double.IsInfinity value then yield path + " must be finite."
                       match minimum with Some lower when value < lower -> yield path + " is below its minimum." | _ -> ()
                       match maximum with Some upper when value > upper -> yield path + " exceeds its maximum." | _ -> () |]
                | EditorValueKind.Choice choices, _ when choices |> Array.exists (fun choice -> editorScalarEqualsSdui scalar choice.Value) -> [||]
                | EditorValueKind.Scale scaleKeys, EditorScalarValue.Text value when Array.contains value scaleKeys -> [||]
                | _ -> [| path + " does not match its editor kind." |]

    let validateEditorSubmission (schema: DynamicTemplateSchema) values =
        schema.Fields
        |> Array.collect (fun field -> editorSubmissionErrors field.Key field.Required field.Kind values)

using System;
using System.Collections;
using System.Collections.Generic;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.UI;

/// <summary>Voice-requested, explicitly confirmed operations on one selected marker.</summary>
public sealed class PinpointOperationWorkflow : MonoBehaviour
{
    private enum Phase { Idle, NeedsInput, Planning, Ready, Executing, Retry, Complete }
    [Serializable] private sealed class Marker
    {
        public string markerId, title, severity, status, notes;
    }
    [Serializable] private sealed class ProposalRequest
    {
        public string operation;
        public Marker marker;
        public string reportId, uploadId;
    }
    [Serializable] private sealed class Arguments
    {
        public string reportTitle = "", templateId = "", destinationId = "", fileName = "", subject = "", message = "";
        public string[] recipients = Array.Empty<string>();
    }
    [Serializable] private sealed class Proposal
    {
        public string proposalId = "", operation = "", reportId = "", uploadId = "", expiresAt = "";
        public Marker marker = null;
        public Arguments arguments = null;
    }
    [Serializable] private sealed class Execution
    {
        public string proposalId = "", operation = "", markerId = "";
        public bool simulated = false;
        public Result result = null;
    }
    [Serializable] private sealed class Result
    {
        public string reportId = "", uploadId = "", messageId = "", url = "", reportUrl = "", deliveryMode = "";
    }
    [Serializable] private sealed class Problem { public string detail = ""; }
    private sealed class ReportContext
    {
        public string reportId, uploadId, snapshot;
    }

    private MarkerDetailsPanel panel;
    private RectTransform canvas;
    private PinpointNoteDictation dictation;
    private PinpointObservationReview review;
    private string proposalUrl, servicesUrl;
    private int timeoutSeconds;
    private GameObject dialog;
    private RectTransform viewport, content;
    private ScrollRect scroll;
    private TMP_Text heading, details, confirmLabel, cancelLabel;
    private Button confirmButton, cancelButton;
    private Phase phase;
    private UnityWebRequest request;
    private Proposal proposal;
    private ProposalRequest submitted;
    private string submittedSnapshot;
    private bool approved;
    private float lastPress = float.NegativeInfinity;
    private float startedAt;
    private readonly Dictionary<string, ReportContext> reports = new();
    public bool IsOpen => dialog != null && dialog.activeInHierarchy;

    public void Initialize(MarkerDetailsPanel markerPanel, RectTransform markerCanvas, string llmProposalUrl,
        string serviceBaseUrl, int timeout, PinpointNoteDictation noteDictation, PinpointObservationReview observationReview)
    {
        panel = markerPanel;
        canvas = markerCanvas;
        dictation = noteDictation;
        review = observationReview;
        proposalUrl = llmProposalUrl.TrimEnd('/');
        servicesUrl = serviceBaseUrl.TrimEnd('/');
        timeoutSeconds = Mathf.Max(1, timeout);
        panel.OnSelectionChanging += SelectionChanging;
        panel.OnMarkerEdited += MarkerEdited;
        CreateDialog();
    }

    public void RequestOperation(string operation)
    {
        if (phase == Phase.Planning || phase == Phase.Ready || phase == Phase.Executing || phase == Phase.Retry)
            return;
        approved = false;
        proposal = null;
        if (operation != "createInspectionReport" && operation != "uploadInspectionReport" && operation != "emailInspectionReport")
        {
            Complete("Unsupported operation. Nothing was executed.");
            return;
        }
        if (dictation.IsBusy || review.IsBusy)
        {
            Complete("Finish dictation or the current AI review first.");
            return;
        }
        if (!ValidUrl(proposalUrl) || !ValidUrl(servicesUrl))
        {
            Complete("Set the operation proposal URL and services base URL on MagicLeapPlatform.");
            return;
        }
        if (panel.SelectedMarker == null)
        {
            NeedsInput("Select a marker first",
                "No marker is selected. Return to the marker view, use Select mode, then aim at a marker sphere and pull the trigger.", operation);
            return;
        }
        var marker = Snapshot();
        if (marker == null)
        {
            NeedsInput("Marker ID is invalid",
                "The selected marker has an invalid ID. Select another marker or create a new marker.", operation);
            return;
        }
        var missing = new List<string>();
        if (string.IsNullOrWhiteSpace(marker.title))
            missing.Add("Title is empty. Enter a title in the marker form.");
        else if (marker.title.Length > 200)
            missing.Add($"Title has {marker.title.Length} characters. Shorten it to 200 characters or fewer.");
        if (string.IsNullOrWhiteSpace(marker.notes))
            missing.Add("Notes are empty. Type a description or use the Notes record button to dictate one.");
        else if (marker.notes.Length > 20000)
            missing.Add($"Notes have {marker.notes.Length} characters. Shorten them to 20,000 characters or fewer.");
        if (missing.Count > 0)
        {
            NeedsInput("Complete the marker form",
                "Selected marker: " + marker.title + "\n\n" + string.Join("\n\n", missing), operation);
            return;
        }
        submittedSnapshot = JsonUtility.ToJson(marker);
        submitted = new ProposalRequest { operation = operation, marker = marker };
        if (operation != "createInspectionReport")
        {
            if (!reports.TryGetValue(marker.markerId, out var report) || report.snapshot != submittedSnapshot)
            {
                NeedsInput("Create a report first",
                    "This marker's current details do not have a created report. Return to the marker and say \"create inspection report\", then review and confirm that proposal.", operation);
                return;
            }
            submitted.reportId = report.reportId;
            if (operation == "emailInspectionReport") submitted.uploadId = report.uploadId;
        }
        phase = Phase.Planning;
        startedAt = Time.unscaledTime;
        Show("Preparing a proposal", "The LLM is preparing the operation and arguments. Nothing has been executed.\n\nYou can cancel while waiting.");
        StartCoroutine(Plan());
    }

    private IEnumerator Plan()
    {
        // Omit optional UUID fields: Unity may serialize null strings as empty strings.
        string json = "{\"operation\":\"" + submitted.operation + "\",\"marker\":" + submittedSnapshot +
            (string.IsNullOrEmpty(submitted.reportId) ? "" : ",\"reportId\":\"" + submitted.reportId + "\"") +
            (string.IsNullOrEmpty(submitted.uploadId) ? "" : ",\"uploadId\":\"" + submitted.uploadId + "\"") + "}";
        using (var upload = JsonPost(proposalUrl, json, timeoutSeconds))
        {
            request = upload;
            yield return upload.SendWebRequest();
            request = null;
            if (upload.result != UnityWebRequest.Result.Success)
            {
                Complete(Failure(upload, "Could not prepare a proposal. Nothing was executed."));
                yield break;
            }
            Proposal candidate = null;
            try { candidate = JsonUtility.FromJson<Proposal>(upload.downloadHandler.text); }
            catch (ArgumentException) { }
            if (candidate == null || !Guid.TryParse(candidate.proposalId, out _) || candidate.operation != submitted.operation ||
                candidate.marker == null || JsonUtility.ToJson(candidate.marker) != submittedSnapshot ||
                candidate.arguments == null || !SameId(candidate.reportId, submitted.reportId) ||
                !SameId(candidate.uploadId, submitted.uploadId) || !Unexpired(candidate.expiresAt))
            {
                Complete("The proposal response was invalid. Nothing was executed.");
                yield break;
            }
            proposal = candidate;
            if (!SnapshotUnchanged())
            {
                CancelUnconfirmed("Marker details changed. Request a new proposal.");
                yield break;
            }
            phase = Phase.Ready;
            Show("Review and confirm", DescribeProposal());
        }
    }

    public void Confirm()
    {
        if (!IsOpen) return;
        if (phase != Phase.Ready && phase != Phase.Retry)
            return;
        if (!approved && (!SnapshotUnchanged() || !Unexpired(proposal.expiresAt)))
        {
            CancelUnconfirmed("Marker details changed or the proposal expired. Request a new proposal.");
            return;
        }
        approved = true;
        phase = Phase.Executing;
        startedAt = Time.unscaledTime;
        Show("Executing approved operation", DescribeProposal() + "\n\nExecuting the arguments you confirmed. Closing the menu cannot undo an approved operation.");
        StartCoroutine(Execute());
    }

    private IEnumerator Execute()
    {
        string url = servicesUrl + "/api/v1/operation-proposals/" + proposal.proposalId + "/confirm";
        using (var upload = JsonPost(url, "{\"confirmed\":true}", 60))
        {
            request = upload;
            yield return upload.SendWebRequest();
            request = null;
            if (upload.result != UnityWebRequest.Result.Success)
            {
                bool retryable = upload.responseCode == 0 || upload.responseCode >= 500;
                phase = retryable ? Phase.Retry : Phase.Complete;
                Show(retryable ? "Execution response unavailable" : "Operation not completed",
                    Failure(upload, "The execution result could not be obtained.") +
                    (retryable ? "\n\nRetry uses the same approved proposal ID to avoid duplicate execution." : "\n\nRequest a new proposal after correcting the problem."));
                yield break;
            }
            Execution result = null;
            try { result = JsonUtility.FromJson<Execution>(upload.downloadHandler.text); }
            catch (ArgumentException) { }
            if (result == null || result.result == null || !SameId(result.proposalId, proposal.proposalId) ||
                !SameId(result.markerId, submitted.marker.markerId) || result.operation != proposal.operation ||
                !Guid.TryParse(result.result.reportId, out _) ||
                (proposal.operation != "createInspectionReport" && !SameId(result.result.reportId, submitted.reportId)) ||
                (proposal.operation == "uploadInspectionReport" && !Guid.TryParse(result.result.uploadId, out _)) ||
                (proposal.operation == "emailInspectionReport" && !Guid.TryParse(result.result.messageId, out _)))
            {
                phase = Phase.Retry;
                Show("Invalid execution response", "The operation may already have completed. Retry will use the same approved proposal ID.");
                yield break;
            }
            string markerId = submitted.marker.markerId;
            if (proposal.operation == "createInspectionReport")
                reports[markerId] = new ReportContext { reportId = result.result.reportId, snapshot = submittedSnapshot };
            else if (proposal.operation == "uploadInspectionReport" && reports.TryGetValue(markerId, out var context))
                context.uploadId = result.result.uploadId;
            phase = Phase.Complete;
            var receipt = new StringBuilder(result.simulated ? "SIMULATED operation completed.\nNo enterprise action was performed.\n" : "Operation completed.\n");
            receipt.Append("\nOperation: ").Append(result.operation).Append("\nMarker: ").Append(result.markerId)
                .Append("\nReport: ").Append(result.result.reportId);
            if (!string.IsNullOrEmpty(result.result.uploadId)) receipt.Append("\nUpload: ").Append(result.result.uploadId);
            if (!string.IsNullOrEmpty(result.result.messageId)) receipt.Append("\nMessage: ").Append(result.result.messageId);
            if (!string.IsNullOrEmpty(result.result.deliveryMode)) receipt.Append("\nEmail mode: ").Append(result.result.deliveryMode);
            if (!string.IsNullOrEmpty(result.result.url)) receipt.Append("\nURL: ").Append(result.result.url);
            if (!string.IsNullOrEmpty(result.result.reportUrl)) receipt.Append("\nURL: ").Append(result.result.reportUrl);
            Show("Operation result", receipt.ToString());
        }
    }

    private string DescribeProposal()
    {
        var args = proposal.arguments;
        var text = new StringBuilder("Operation: ").Append(proposal.operation)
            .Append("\nMarker: ").Append(submitted.marker.markerId);
        if (!string.IsNullOrEmpty(proposal.reportId)) text.Append("\nReport: ").Append(proposal.reportId);
        switch (proposal.operation)
        {
            case "createInspectionReport":
                text.Append("\nReport title: ").Append(args.reportTitle).Append("\nTemplate: ").Append(args.templateId);
                break;
            case "uploadInspectionReport":
                text.Append("\nDestination: ").Append(args.destinationId).Append("\nFilename: ").Append(args.fileName);
                break;
            case "emailInspectionReport":
                text.Append("\nRecipients: ").Append(string.Join(", ", args.recipients ?? Array.Empty<string>()))
                    .Append("\nSubject: ").Append(args.subject).Append("\nMessage:\n").Append(args.message)
                    .Append("\nMode: ").Append(string.IsNullOrEmpty(proposal.uploadId) ? "Attachment" : "Link")
                    .Append(string.IsNullOrEmpty(proposal.uploadId) ? "" : "\nUpload: " + proposal.uploadId);
                break;
        }
        text.Append("\n\nSelected marker snapshot\nTitle: ").Append(submitted.marker.title)
            .Append("\nSeverity: ").Append(submitted.marker.severity).Append("\nStatus: ").Append(submitted.marker.status)
            .Append("\nNotes:\n").Append(submitted.marker.notes)
            .Append("\n\nConfirm these arguments to execute, or cancel.\nExpires: ")
            .Append(PinpointTimestamp.FormatDisplay(proposal.expiresAt));
        return text.ToString();
    }

    public void Cancel()
    {
        if (phase == Phase.Executing) return;
        CancelUnconfirmed(null);
    }

    private void CancelUnconfirmed(string message)
    {
        string canceledId = !approved ? proposal?.proposalId : null;
        AbortRequest();
        proposal = null;
        approved = false;
        phase = Phase.Idle;
        if (dialog != null) dialog.SetActive(false);
        if (!string.IsNullOrEmpty(canceledId) && isActiveAndEnabled) StartCoroutine(DeleteProposal(canceledId));
        if (!string.IsNullOrEmpty(message)) Complete(message);
    }

    private IEnumerator DeleteProposal(string id)
    {
        using var delete = UnityWebRequest.Delete(proposalUrl + "/" + id);
        delete.timeout = 10;
        yield return delete.SendWebRequest();
    }

    private void SelectionChanging()
    {
        if (phase != Phase.Executing && phase != Phase.Retry) CancelUnconfirmed(null);
    }
    private void MarkerEdited()
    {
        if (phase == Phase.Planning || phase == Phase.Ready)
            CancelUnconfirmed("Marker details changed. Request a new proposal.");
    }
    private Marker Snapshot()
    {
        var marker = panel.SelectedMarker;
        if (marker == null || !Guid.TryParse(marker.MarkerId, out var id)) return null;
        return new Marker { markerId = id.ToString("D"), title = marker.Title, severity = marker.Severity.ToString(),
            status = marker.Status.ToString(), notes = marker.RawNote };
    }
    private bool SnapshotUnchanged()
    {
        var current = Snapshot();
        return current != null && JsonUtility.ToJson(current) == submittedSnapshot;
    }
    private static bool SameId(string first, string second) =>
        string.IsNullOrEmpty(first) && string.IsNullOrEmpty(second) ||
        Guid.TryParse(first, out var a) && Guid.TryParse(second, out var b) && a == b;
    private static bool Unexpired(string value) => DateTimeOffset.TryParse(value, out var date) && date > DateTimeOffset.UtcNow;
    private static bool ValidUrl(string value) => Uri.TryCreate(value, UriKind.Absolute, out var uri) &&
        (uri.Scheme == "http" || uri.Scheme == "https") && (Application.isEditor || !uri.IsLoopback);
    private static UnityWebRequest JsonPost(string url, string body, int timeout)
    {
        var upload = new UnityWebRequest(url, UnityWebRequest.kHttpVerbPOST)
        {
            uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(body)),
            downloadHandler = new DownloadHandlerBuffer(), timeout = timeout
        };
        upload.SetRequestHeader("Content-Type", "application/json");
        return upload;
    }
    private static string Failure(UnityWebRequest upload, string fallback)
    {
        try
        {
            var problem = JsonUtility.FromJson<Problem>(upload.downloadHandler.text);
            if (!string.IsNullOrWhiteSpace(problem?.detail)) return problem.detail;
        }
        catch (ArgumentException) { }
        return fallback + "\nHTTP " + upload.responseCode + ". Check that the PC services are running.";
    }

    private void CreateDialog()
    {
        dialog = new GameObject("OperationProposalPanel", typeof(RectTransform), typeof(Image));
        dialog.layer = canvas.gameObject.layer;
        var rect = (RectTransform)dialog.transform;
        rect.SetParent(canvas, false);
        rect.anchorMin = rect.anchorMax = new Vector2(0.5f, 0.5f);
        rect.sizeDelta = new Vector2(560f, 640f);
        dialog.GetComponent<Image>().color = new Color(0.035f, 0.08f, 0.12f, 1f);
        heading = Label("Heading", rect, 26f);
        var headingRect = (RectTransform)heading.transform;
        headingRect.anchorMin = new Vector2(0f, 1f); headingRect.anchorMax = Vector2.one;
        headingRect.pivot = new Vector2(0.5f, 1f);
        headingRect.offsetMin = new Vector2(20f, -60f); headingRect.offsetMax = new Vector2(-20f, -12f);

        var view = new GameObject("ProposalViewport", typeof(RectTransform), typeof(Image), typeof(RectMask2D), typeof(ScrollRect));
        view.layer = dialog.layer;
        viewport = (RectTransform)view.transform;
        viewport.SetParent(rect, false);
        viewport.anchorMin = Vector2.zero; viewport.anchorMax = Vector2.one;
        viewport.offsetMin = new Vector2(20f, 82f); viewport.offsetMax = new Vector2(-20f, -68f);
        view.GetComponent<Image>().color = new Color(1f, 1f, 1f, 0.025f);
        details = Label("ProposalArguments", viewport, 20f);
        content = (RectTransform)details.transform;
        content.anchorMin = new Vector2(0f, 1f); content.anchorMax = Vector2.one;
        content.pivot = new Vector2(0.5f, 1f); content.sizeDelta = Vector2.zero;
        scroll = view.GetComponent<ScrollRect>();
        scroll.viewport = viewport; scroll.content = content; scroll.horizontal = false;
        scroll.movementType = ScrollRect.MovementType.Clamped;
        confirmButton = Button("ConfirmOperationButton", rect, false, out confirmLabel);
        cancelButton = Button("CancelOperationButton", rect, true, out cancelLabel);
        dialog.SetActive(false);
    }
    private TMP_Text Label(string name, RectTransform parent, float size)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(TextMeshProUGUI));
        go.layer = parent.gameObject.layer; go.transform.SetParent(parent, false);
        var text = go.GetComponent<TextMeshProUGUI>();
        text.font = panel.NoteInput.textComponent.font; text.fontSize = size;
        text.color = Color.white; text.richText = false; text.raycastTarget = false;
        text.textWrappingMode = TextWrappingModes.Normal; text.alignment = TextAlignmentOptions.TopLeft;
        return text;
    }
    private Button Button(string name, RectTransform parent, bool right, out TMP_Text label)
    {
        var go = new GameObject(name, typeof(RectTransform), typeof(Image), typeof(Button));
        go.layer = parent.gameObject.layer;
        var rect = (RectTransform)go.transform; rect.SetParent(parent, false);
        rect.anchorMin = rect.anchorMax = rect.pivot = new Vector2(right ? 1f : 0f, 0f);
        rect.anchoredPosition = new Vector2(right ? -20f : 20f, 20f); rect.sizeDelta = new Vector2(250f, 46f);
        var image = go.GetComponent<Image>(); image.color = new Color(0.1f, 0.3f, 0.42f, 1f);
        var button = go.GetComponent<Button>(); button.targetGraphic = image;
        label = Label("Label", rect, 20f); label.alignment = TextAlignmentOptions.Center;
        var labelRect = (RectTransform)label.transform; labelRect.anchorMin = Vector2.zero; labelRect.anchorMax = Vector2.one;
        labelRect.offsetMin = labelRect.offsetMax = Vector2.zero;
        return button;
    }
    private void Show(string title, string text)
    {
        dialog.SetActive(true); dialog.transform.SetAsLastSibling();
        heading.text = title; details.text = text;
        bool needsInput = phase == Phase.NeedsInput;
        heading.color = needsInput ? new Color(1f, 0.76f, 0.35f, 1f) : Color.white;
        dialog.GetComponent<Image>().color = needsInput ? new Color(0.18f, 0.07f, 0.025f, 1f) :
            new Color(0.035f, 0.08f, 0.12f, 1f);
        content.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical,
            Mathf.Max(viewport.rect.height, details.GetPreferredValues(text, viewport.rect.width, Mathf.Infinity).y + 8f));
        scroll.StopMovement(); scroll.verticalNormalizedPosition = 1f;
        bool canConfirm = phase == Phase.Ready || phase == Phase.Retry;
        confirmButton.gameObject.SetActive(canConfirm);
        confirmButton.interactable = canConfirm;
        confirmLabel.text = phase == Phase.Retry ? "Retry approved operation" : "Confirm operation";
        cancelButton.gameObject.SetActive(phase != Phase.Executing);
        cancelButton.interactable = phase != Phase.Executing;
        cancelLabel.text = phase == Phase.NeedsInput ? "Back to marker" :
            phase == Phase.Planning || phase == Phase.Ready ? "Cancel" : "Close";
        var cancelRect = (RectTransform)cancelButton.transform;
        cancelRect.anchorMin = cancelRect.anchorMax = cancelRect.pivot = new Vector2(canConfirm ? 1f : 0.5f, 0f);
        cancelRect.anchoredPosition = new Vector2(canConfirm ? -20f : 0f, 20f);
    }
    private void Complete(string message) { phase = Phase.Complete; Show("Operation not prepared", message); }
    private void NeedsInput(string title, string message, string operation)
    {
        string command = operation == "createInspectionReport" ? "create inspection report" :
            operation == "uploadInspectionReport" ? "upload inspection report" : "mail inspection report";
        string action = operation == "createInspectionReport" ? "create report" :
            operation == "uploadInspectionReport" ? "upload report" : "email report";
        phase = Phase.NeedsInput;
        Show("Cannot " + action, "Missing or invalid information\n" + title + "\n\n" + message +
            "\n\nChoose Back to marker to make these changes, then say \"" + command +
            "\" again.\n\nNo proposal has been requested. Nothing has been executed.");
    }
    public bool TryHandlePress(Ray ray)
    {
        if (!IsOpen) return false;
        if (Time.unscaledTime - lastPress < 0.3f) return true;
        lastPress = Time.unscaledTime;
        if (confirmButton.gameObject.activeInHierarchy && Hit((RectTransform)confirmButton.transform, ray) && confirmButton.interactable) Confirm();
        else if (Hit((RectTransform)cancelButton.transform, ray) && cancelButton.interactable) Cancel();
        return true;
    }
    public bool IsScrollTargeted(Ray ray) => IsOpen && Hit(viewport, ray);
    public void ScrollProposal(float lines)
    {
        float overflow = content.rect.height - viewport.rect.height;
        if (overflow <= 0f) return;
        scroll.StopMovement();
        scroll.verticalNormalizedPosition = Mathf.Clamp01(scroll.verticalNormalizedPosition - lines * details.fontSize * 1.2f / overflow);
    }
    private static bool Hit(RectTransform rect, Ray ray)
    {
        if (!new Plane(rect.forward, rect.position).Raycast(ray, out float distance)) return false;
        var point = rect.InverseTransformPoint(ray.GetPoint(distance));
        return rect.rect.Contains(new Vector2(point.x, point.y));
    }
    private void Update()
    {
        if (canvas == null || dialog == null) return;
        if (!canvas.gameObject.activeInHierarchy && (phase == Phase.Planning || phase == Phase.Ready)) CancelUnconfirmed(null);
        if (phase == Phase.Planning || phase == Phase.Executing)
        {
            int elapsed = Mathf.FloorToInt(Time.unscaledTime - startedAt);
            heading.text = (phase == Phase.Planning ? "Preparing proposal" : "Executing approved operation") + $" {elapsed / 60}:{elapsed % 60:00}";
        }
    }
    private void AbortRequest()
    {
        request?.Abort(); StopAllCoroutines(); request?.Dispose(); request = null;
    }
    private void OnDisable()
    {
        if (phase == Phase.Executing)
        {
            AbortRequest(); phase = Phase.Retry;
            Show("Execution response interrupted", "The approved operation may have completed. Retry uses the same proposal ID.");
        }
        else CancelUnconfirmed(null);
    }
    private void OnApplicationPause(bool paused) { if (paused) OnDisable(); }
    private void OnDestroy()
    {
        if (panel != null) { panel.OnSelectionChanging -= SelectionChanging; panel.OnMarkerEdited -= MarkerEdited; }
        if (dialog != null) Destroy(dialog);
    }
}

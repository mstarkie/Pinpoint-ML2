using System;
using System.Collections;
using System.Text;
using TMPro;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.UI;

/// <summary>Submits the selected observation to the provider-independent Pinpoint API.</summary>
public sealed class PinpointObservationReview : MonoBehaviour
{
    private MarkerDetailsPanel panel;
    private PinpointNoteDictation dictation;
    private string endpoint;
    private int timeoutSeconds;
    private Button reviewButton;
    private TMP_Text buttonLabel;
    private TMP_Text statusLabel;
    private UnityWebRequest request;
    private PinpointMarkerModel targetMarker;
    private bool reviewing;
    private float startedAt;
    private float lastPress = float.NegativeInfinity;
    public bool IsBusy => reviewing;

    [Serializable]
    private sealed class ReviewRequest
    {
        public string markerId;
        public string title;
        public string severity;
        public string status;
        public string notes;
    }

    [Serializable]
    private sealed class ReviewResponse
    {
        public string markerId = "";
        public string feedback = "";
        public string reviewedAt = "";
    }

    public void Initialize(MarkerDetailsPanel markerPanel, string serviceUrl, int timeout,
        PinpointNoteDictation noteDictation)
    {
        panel = markerPanel;
        endpoint = serviceUrl;
        timeoutSeconds = Mathf.Max(1, timeout);
        dictation = noteDictation;
        panel.OnSelectionChanging += Cancel;
        CreateControls();
    }

    private void CreateControls()
    {
        var notesRect = (RectTransform)panel.NoteInput.transform;
        float width = notesRect.sizeDelta.x;
        var row = new GameObject("ObservationReviewControls", typeof(RectTransform));
        row.layer = notesRect.gameObject.layer;
        var rowRect = (RectTransform)row.transform;
        rowRect.SetParent(notesRect.parent, false);
        rowRect.SetSiblingIndex(notesRect.GetSiblingIndex() + 1);
        rowRect.sizeDelta = new Vector2(width, 96f);

        var buttonObject = new GameObject("ReviewObservationButton", typeof(RectTransform), typeof(Image), typeof(Button));
        buttonObject.layer = row.layer;
        var buttonRect = (RectTransform)buttonObject.transform;
        buttonRect.SetParent(rowRect, false);
        buttonRect.anchorMin = buttonRect.anchorMax = new Vector2(0.5f, 1f);
        buttonRect.pivot = new Vector2(0.5f, 1f);
        buttonRect.sizeDelta = new Vector2(width, 44f);
        var image = buttonObject.GetComponent<Image>();
        image.color = new Color(0.1f, 0.32f, 0.48f, 1f);
        reviewButton = buttonObject.GetComponent<Button>();
        reviewButton.targetGraphic = image;
        // The headset handles trigger-down directly, as it does for the record button.
        // No onClick listener: trigger release must not submit a second request.

        buttonLabel = CreateLabel("Label", buttonRect, 22f);
        buttonLabel.alignment = TextAlignmentOptions.Center;
        var labelRect = (RectTransform)buttonLabel.transform;
        labelRect.anchorMin = Vector2.zero;
        labelRect.anchorMax = Vector2.one;
        labelRect.offsetMin = labelRect.offsetMax = Vector2.zero;

        statusLabel = CreateLabel("ReviewStatus", rowRect, 20f);
        var statusRect = (RectTransform)statusLabel.transform;
        statusRect.anchorMin = statusRect.anchorMax = new Vector2(0.5f, 0f);
        statusRect.pivot = new Vector2(0.5f, 0f);
        statusRect.sizeDelta = new Vector2(width, 48f);
        statusLabel.alignment = TextAlignmentOptions.MidlineLeft;

        // Make room for the additional row while keeping the form's upper edge fixed.
        var layout = notesRect.parent.GetComponent<VerticalLayoutGroup>();
        float extraHeight = rowRect.sizeDelta.y + (layout != null ? layout.spacing : 0f);
        var formRect = (RectTransform)panel.transform;
        formRect.SetSizeWithCurrentAnchors(RectTransform.Axis.Vertical, formRect.rect.height + extraHeight);
        formRect.anchoredPosition += Vector2.down * extraHeight * (1f - formRect.pivot.y);
        SetStatus("Submit this observation for AI feedback.");
        RefreshButton();
    }

    private TMP_Text CreateLabel(string objectName, RectTransform parent, float fontSize)
    {
        var labelObject = new GameObject(objectName, typeof(RectTransform), typeof(TextMeshProUGUI));
        labelObject.layer = parent.gameObject.layer;
        labelObject.transform.SetParent(parent, false);
        var label = labelObject.GetComponent<TextMeshProUGUI>();
        label.font = panel.NoteInput.textComponent.font;
        label.fontSize = fontSize;
        label.color = Color.white;
        label.textWrappingMode = TextWrappingModes.Normal;
        label.raycastTarget = false;
        label.richText = false;
        return label;
    }

    public bool TryHandleReviewPress(Ray ray)
    {
        if (reviewButton == null || !reviewButton.gameObject.activeInHierarchy)
            return false;
        var rect = (RectTransform)reviewButton.transform;
        if (!new Plane(rect.forward, rect.position).Raycast(ray, out float distance))
            return false;
        Vector3 point = rect.InverseTransformPoint(ray.GetPoint(distance));
        if (!rect.rect.Contains(new Vector2(point.x, point.y)))
            return false;

        // Consume hits even while disabled so a press cannot place/select a marker behind the form.
        if (Time.unscaledTime - lastPress > 0.25f)
        {
            lastPress = Time.unscaledTime;
            Submit();
        }
        return true;
    }

    private void Submit()
    {
        if (reviewing || panel.SelectedMarker == null)
            return;
        if (dictation != null && dictation.IsBusy)
        {
            SetStatus("Finish recording or transcription first.");
            return;
        }
        if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) ||
            (uri.Scheme != "http" && uri.Scheme != "https") || (!Application.isEditor && uri.IsLoopback))
        {
            SetStatus("Set the PC observation review URL.");
            return;
        }

        var marker = panel.SelectedMarker;
        if (!Guid.TryParse(marker.MarkerId, out var markerId))
        {
            SetStatus("This marker has an invalid ID.");
            return;
        }
        if (string.IsNullOrWhiteSpace(marker.Title) || marker.Title.Length > 200)
        {
            SetStatus("Enter a title of 1-200 characters.");
            return;
        }
        if (string.IsNullOrWhiteSpace(marker.RawNote) || marker.RawNote.Length > 20000)
        {
            SetStatus("Enter notes of 1-20,000 characters.");
            return;
        }

        var payload = new ReviewRequest
        {
            markerId = markerId.ToString("D"),
            title = marker.Title,
            severity = marker.Severity.ToString(),
            status = marker.Status.ToString(),
            notes = marker.RawNote
        };
        targetMarker = marker;
        reviewing = true;
        startedAt = Time.unscaledTime;
        SetStatus("Reviewing... this may take a few minutes.");
        RefreshButton();
        StartCoroutine(Review(JsonUtility.ToJson(payload), markerId));
    }

    private IEnumerator Review(string json, Guid submittedId)
    {
        using (var upload = new UnityWebRequest(endpoint, UnityWebRequest.kHttpVerbPOST))
        {
            upload.uploadHandler = new UploadHandlerRaw(Encoding.UTF8.GetBytes(json));
            upload.downloadHandler = new DownloadHandlerBuffer();
            upload.SetRequestHeader("Content-Type", "application/json");
            upload.SetRequestHeader("Accept", "application/json, application/problem+json");
            upload.timeout = timeoutSeconds;
            request = upload;
            yield return upload.SendWebRequest();
            request = null;
            reviewing = false;
            RefreshButton();

            if (upload.result != UnityWebRequest.Result.Success)
            {
                SetStatus(ErrorMessage(upload.responseCode));
                Debug.LogWarning($"Pinpoint observation review failed: HTTP {upload.responseCode}, {upload.error}", this);
                yield break;
            }

            ReviewResponse response = null;
            try
            {
                response = JsonUtility.FromJson<ReviewResponse>(upload.downloadHandler.text);
            }
            catch (ArgumentException) { }

            if (response == null || string.IsNullOrWhiteSpace(response.feedback) ||
                !Guid.TryParse(response.markerId, out var returnedId) || returnedId != submittedId)
            {
                SetStatus("Invalid review response. Notes unchanged.");
                yield break;
            }
            if (targetMarker == null || panel.SelectedMarker != targetMarker)
                yield break;

            // Append to the current text: edits/dictation made while waiting are preserved.
            string timestamp = PinpointTimestamp.FormatDisplay(response.reviewedAt, "");
            string heading = string.IsNullOrEmpty(timestamp) ? "AI feedback" : $"AI feedback ({timestamp})";
            panel.AppendTranscribedNote("\n" + heading + "\n" + response.feedback.Trim());
            SetStatus("Feedback added to Notes. Save to keep it.");
            targetMarker = null;
        }
    }

    private static string ErrorMessage(long status)
    {
        switch (status)
        {
            case 400: return "Observation rejected. Check the form fields.";
            case 502: return "The model could not finish a review. Try again.";
            case 503: return "Model unavailable. Check Ollama on the PC.";
            case 504: return "Model timed out. Try again or allow more time.";
            default: return "Review failed. Check the service URL and PC.";
        }
    }

    private void Update()
    {
        if (reviewing)
        {
            int elapsed = Mathf.FloorToInt(Time.unscaledTime - startedAt);
            buttonLabel.text = $"Reviewing... {elapsed / 60}:{elapsed % 60:00}";
        }
        RefreshButton();
    }

    private void RefreshButton()
    {
        if (reviewButton == null)
            return;
        reviewButton.interactable = !reviewing && panel.SelectedMarker != null && (dictation == null || !dictation.IsBusy);
        if (!reviewing)
            buttonLabel.text = "Review with AI";
    }

    private void SetStatus(string message)
    {
        if (statusLabel != null)
            statusLabel.text = message;
    }

    private void Cancel()
    {
        bool wasReviewing = reviewing;
        request?.Abort();
        StopAllCoroutines();
        request?.Dispose();
        request = null;
        reviewing = false;
        targetMarker = null;
        if (wasReviewing)
            SetStatus("Review canceled. Submit again when ready.");
        RefreshButton();
    }

    private void OnDisable() => Cancel();

    private void OnApplicationPause(bool paused)
    {
        if (paused)
            Cancel();
    }

    private void OnDestroy()
    {
        if (panel != null)
            panel.OnSelectionChanging -= Cancel;
    }
}

using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Text;
using MagicLeap.Android;
using TMPro;
using UnityEngine;
using UnityEngine.Networking;
using UnityEngine.UI;
using UnityEngine.XR.MagicLeap;

public sealed class PinpointNoteDictation : MonoBehaviour
{
    private const int MaximumSeconds = 60;
    private MarkerDetailsPanel panel;
    private TMP_Text notesHeading;
    private Button recordButton;
    private Image recordIcon;
    private string endpoint;
    private Action<bool> captureStateChanged;
    private MLAudioInput.BufferClip capture;
    private PinpointMarkerModel targetMarker;
    private UnityWebRequest request;
    private bool waitingForPermission;
    private bool transcribing;
    private float recordingStarted;
    private float transcriptionStarted;
    private float lastButtonPress = float.NegativeInfinity;
    private Sprite circle;
    private Texture2D circleTexture;

    public bool IsBusy => waitingForPermission || capture != null || transcribing;

    [Serializable]
    private class TranscriptionResponse
    {
        public string text;
    }

    [Serializable]
    private sealed class TranscriptionProblem
    {
        public string detail = "";
    }

    public void Initialize(MarkerDetailsPanel markerPanel, string serviceUrl, Action<bool> onCaptureStateChanged)
    {
        panel = markerPanel;
        endpoint = serviceUrl;
        captureStateChanged = onCaptureStateChanged;
        panel.OnSelectionChanging += Cancel;
        CreateRecordButton();
    }

    private void CreateRecordButton()
    {
        var notesLabel = panel.NoteInput.transform.parent.Find("RawNoteLabel");
        notesHeading = notesLabel.GetComponent<TMP_Text>();
        var originalRect = (RectTransform)notesLabel;
        int siblingIndex = originalRect.GetSiblingIndex();
        var header = new GameObject("NotesHeader", typeof(RectTransform));
        var headerRect = (RectTransform)header.transform;
        headerRect.SetParent(originalRect.parent, false);
        headerRect.SetSiblingIndex(siblingIndex);
        headerRect.sizeDelta = new Vector2(originalRect.sizeDelta.x, 44f);
        originalRect.SetParent(headerRect, false);
        originalRect.anchorMin = Vector2.zero;
        originalRect.anchorMax = Vector2.one;
        originalRect.offsetMin = Vector2.zero;
        originalRect.offsetMax = new Vector2(-50f, 0f);
        notesHeading.alignment = TextAlignmentOptions.MidlineLeft;
        notesHeading.fontSize = 20f;
        notesHeading.textWrappingMode = TextWrappingModes.Normal;

        var buttonObject = new GameObject("RecordNotesButton", typeof(RectTransform), typeof(Image), typeof(Button));
        var buttonRect = (RectTransform)buttonObject.transform;
        buttonRect.SetParent(headerRect, false);
        buttonRect.anchorMin = buttonRect.anchorMax = new Vector2(1f, 0.5f);
        buttonRect.pivot = new Vector2(1f, 0.5f);
        buttonRect.sizeDelta = new Vector2(44f, 44f);
        var background = buttonObject.GetComponent<Image>();
        background.color = new Color(0.15f, 0.2f, 0.25f, 1f);
        recordButton = buttonObject.GetComponent<Button>();
        recordButton.targetGraphic = background;
        // Headset trigger presses are handled directly so one press cannot also fire a release click.
        var iconObject = new GameObject("RecordIcon", typeof(RectTransform), typeof(Image));
        var iconRect = (RectTransform)iconObject.transform;
        iconRect.SetParent(buttonRect, false);
        iconRect.sizeDelta = new Vector2(22f, 22f);
        recordIcon = iconObject.GetComponent<Image>();
        recordIcon.raycastTarget = false;
        circleTexture = new Texture2D(32, 32, TextureFormat.RGBA32, false);
        for (int y = 0; y < 32; y++)
        {
            for (int x = 0; x < 32; x++)
                circleTexture.SetPixel(x, y, Vector2.Distance(new Vector2(x, y), new Vector2(15.5f, 15.5f)) <= 15f ? Color.white : Color.clear);
        }
        circleTexture.Apply();
        circle = Sprite.Create(circleTexture, new Rect(0, 0, 32, 32), new Vector2(0.5f, 0.5f));
        SetStatus("Notes");
    }

    public bool TryHandleRecordPress(Ray ray)
    {
        if (recordButton == null || !recordButton.gameObject.activeInHierarchy)
            return false;
        var rect = (RectTransform)recordButton.transform;
        if (!new Plane(rect.forward, rect.position).Raycast(ray, out float distance))
            return false;
        Vector3 point = rect.InverseTransformPoint(ray.GetPoint(distance));
        if (!rect.rect.Contains(new Vector2(point.x, point.y)))
            return false;

        if (!waitingForPermission && !transcribing && Time.unscaledTime - lastButtonPress > 0.25f)
        {
            lastButtonPress = Time.unscaledTime;
            if (capture != null)
                StopAndSubmit();
            else
                RequestRecording();
        }
        return true;
    }

    private void RequestRecording()
    {
        if (panel.SelectedMarker == null)
            return;
        if (!Uri.TryCreate(endpoint, UriKind.Absolute, out var uri) ||
            (uri.Scheme != "http" && uri.Scheme != "https") || uri.IsLoopback)
        {
            SetStatus("Notes - set the PC service URL");
            return;
        }
        waitingForPermission = true;
        SetStatus("Notes - microphone permission");
        Permissions.RequestPermission("android.permission.RECORD_AUDIO", BeginRecording, _ =>
        {
            if (this == null || !waitingForPermission)
                return;
            waitingForPermission = false;
            SetStatus("Notes - microphone denied");
        });
    }

    private void BeginRecording(string permission)
    {
        if (this == null || !isActiveAndEnabled || !waitingForPermission)
            return;
        waitingForPermission = false;
        targetMarker = panel.SelectedMarker;
        if (targetMarker == null)
            return;
        try
        {
            captureStateChanged?.Invoke(true);
            var type = MLAudioInput.MicCaptureType.VoiceCapture;
            capture = new MLAudioInput.BufferClip(type, MaximumSeconds + 5, MLAudioInput.GetSampleRate(type));
            recordingStarted = Time.unscaledTime;
            SetStatus("Notes - recording, press to stop");
        }
        catch (Exception exception)
        {
            ReleaseCapture();
            SetStatus("Notes - microphone unavailable");
            Debug.LogWarning($"Pinpoint recording failed: {exception.Message}", this);
        }
    }

    private void Update()
    {
        if (capture != null && Time.unscaledTime - recordingStarted >= MaximumSeconds)
            StopAndSubmit();
        if (transcribing && notesHeading != null)
        {
            int elapsed = Mathf.FloorToInt(Time.unscaledTime - transcriptionStarted);
            notesHeading.text = $"Notes - transcribing {elapsed / 60}:{elapsed % 60:00}";
        }
    }

    private void StopAndSubmit()
    {
        AudioClip clip = null;
        byte[] wav;
        try
        {
            if (capture.BufferPosition == 0)
            {
                SetStatus("Notes - no audio recorded");
                return;
            }
            clip = capture.FlushToClip();
            var samples = new float[clip.samples * clip.channels];
            if (!clip.GetData(samples, 0))
                throw new InvalidOperationException("Unable to read microphone samples.");
            wav = PinpointWaveEncoder.Encode(samples, clip.frequency, clip.channels);
            Debug.Log($"Pinpoint dictation audio: {clip.length:F2}s, {clip.frequency}Hz, {clip.channels} channel(s), {wav.Length} bytes.", this);
        }
        catch (Exception exception)
        {
            SetStatus("Notes - unable to read recording");
            Debug.LogWarning($"Pinpoint recording failed: {exception.Message}", this);
            return;
        }
        finally
        {
            ReleaseCapture();
            if (clip != null)
                Destroy(clip);
        }
        transcribing = true;
        transcriptionStarted = Time.unscaledTime;
        SetStatus("Notes - transcribing...");
        StartCoroutine(Transcribe(wav));
    }

    private IEnumerator Transcribe(byte[] wav)
    {
        var form = new List<IMultipartFormSection>
        {
            new MultipartFormFileSection("audio", wav, "note.wav", "audio/wav")
        };
        using (var upload = UnityWebRequest.Post(endpoint, form))
        {
            request = upload;
            upload.timeout = 150;
            yield return upload.SendWebRequest();
            request = null;
            transcribing = false;
            if (upload.result != UnityWebRequest.Result.Success)
            {
                string detail = "";
                try { detail = JsonUtility.FromJson<TranscriptionProblem>(upload.downloadHandler.text)?.detail ?? ""; }
                catch (ArgumentException) { }
                SetStatus(TranscriptionFailureStatus(upload));
                Debug.LogWarning($"Pinpoint transcription failed after {Time.unscaledTime - transcriptionStarted:F1}s: " +
                    $"HTTP {upload.responseCode}, {upload.error}, requestId={upload.GetResponseHeader("X-Request-ID")}. {detail}", this);
                yield break;
            }
            Debug.Log($"Pinpoint transcription completed in {Time.unscaledTime - transcriptionStarted:F1}s, " +
                $"requestId={upload.GetResponseHeader("X-Request-ID")}.", this);
            TranscriptionResponse response;
            try
            {
                response = JsonUtility.FromJson<TranscriptionResponse>(upload.downloadHandler.text);
            }
            catch (ArgumentException)
            {
                SetStatus("Notes - invalid service response");
                yield break;
            }
            if (response == null || string.IsNullOrWhiteSpace(response.text))
            {
                SetStatus("Notes - no speech recognized");
                yield break;
            }
            if (targetMarker != null && targetMarker == panel.SelectedMarker)
                panel.AppendTranscribedNote(response.text.Trim());
            SetStatus("Notes");
        }
    }

    private static string TranscriptionFailureStatus(UnityWebRequest upload)
    {
        switch (upload.responseCode)
        {
            case 400: return "Notes - invalid recording. Try again.";
            case 413: return "Notes - recording too large.";
            case 429: return "Notes - speech service busy. Try shortly.";
            case 502: return "Notes - speech engine failed. Check PC.";
            case 503: return "Notes - speech service unavailable.";
            case 504: return "Notes - speech timed out. Try again.";
            case 0:
                return upload.error != null && upload.error.IndexOf("timeout", StringComparison.OrdinalIgnoreCase) >= 0 ?
                    "Notes - request timed out. Check PC." : "Notes - connection failed. Check Wi-Fi.";
            default: return "Notes - transcription failed. Check PC.";
        }
    }

    private void SetStatus(string message)
    {
        if (notesHeading == null)
            return;
        notesHeading.text = message;
        recordButton.interactable = !waitingForPermission && !transcribing;
        recordIcon.sprite = capture != null ? null : circle;
        recordIcon.color = transcribing ? Color.yellow : Color.red;
    }

    private void ReleaseCapture()
    {
        if (capture == null)
        {
            captureStateChanged?.Invoke(false);
            return;
        }
        capture.Dispose();
        capture = null;
        captureStateChanged?.Invoke(false);
        SetStatus(notesHeading.text);
    }

    private void Cancel()
    {
        waitingForPermission = false;
        if (request != null)
        {
            request.Abort();
            request.Dispose();
        }
        StopAllCoroutines();
        request = null;
        transcribing = false;
        ReleaseCapture();
        targetMarker = null;
        SetStatus("Notes");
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
        if (circle != null)
            Destroy(circle);
        if (circleTexture != null)
            Destroy(circleTexture);
    }
}

internal static class PinpointWaveEncoder
{
    public static byte[] Encode(float[] samples, int sampleRate, int channels)
    {
        using var stream = new MemoryStream();
        using var writer = new BinaryWriter(stream, Encoding.ASCII);
        int dataSize = checked(samples.Length * sizeof(short));
        writer.Write(Encoding.ASCII.GetBytes("RIFF"));
        writer.Write(36 + dataSize);
        writer.Write(Encoding.ASCII.GetBytes("WAVEfmt "));
        writer.Write(16);
        writer.Write((short)1);
        writer.Write((short)channels);
        writer.Write(sampleRate);
        writer.Write(sampleRate * channels * sizeof(short));
        writer.Write((short)(channels * sizeof(short)));
        writer.Write((short)16);
        writer.Write(Encoding.ASCII.GetBytes("data"));
        writer.Write(dataSize);
        foreach (float sample in samples)
            writer.Write((short)(Math.Max(-1f, Math.Min(1f, sample)) * short.MaxValue));
        return stream.ToArray();
    }
}

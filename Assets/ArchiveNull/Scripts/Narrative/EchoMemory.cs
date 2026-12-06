using System.Collections;
using TMPro;
using UnityEngine;
using UnityEngine.InputSystem;
using UnityEngine.UI;
using UnityEngine.Rendering.Universal;

namespace ArchiveNull.Narrative
{
    public sealed class EchoMemory : MonoBehaviour
    {
        public static bool IsPlaying {get;private set;}
        private static int finishedFrame=-1;
        public static bool BlocksInput=>IsPlaying || finishedFrame==Time.frameCount;
        private GameObject stage,screen,cameraHost;
        private RenderTexture texture;
        private Material shadow;
        public void Play(Vector3 origin,string echoId,string subtitle)
        {
            if(IsPlaying) return;
            GameTelemetry.Record("echo_started",echoId);
            StartCoroutine(Replay(origin,echoId,subtitle));
        }
        private IEnumerator Replay(Vector3 origin,string echoId,string subtitle)
        {
            IsPlaying=true;
            Camera eyes=Camera.main;
            float scale=Mathf.Max(.5f,Mathf.Abs(eyes.transform.lossyScale.y));
            // The origin is captured before the object is moved into the player's hands.
            stage = new GameObject("Echo mist");
            stage.transform.position = origin + Vector3.up * (.12f * scale);
            stage.transform.localScale = Vector3.one * scale;
            shadow = new Material(Resources.Load<Shader>("EchoMist"));
            var particles = stage.AddComponent<ParticleSystem>();
            var main = particles.main;
            main.startLifetime = new ParticleSystem.MinMaxCurve(1.6f, 2.8f);
            main.startSpeed = new ParticleSystem.MinMaxCurve(.04f, .16f);
            main.startSize = new ParticleSystem.MinMaxCurve(.28f, .68f);
            main.startColor = new Color(.43f, .63f, .72f, .26f);
            main.startRotation = new ParticleSystem.MinMaxCurve(0f, Mathf.PI * 2f);
            main.maxParticles = 100;
            main.scalingMode = ParticleSystemScalingMode.Hierarchy;
            var shape = particles.shape;
            shape.shapeType = ParticleSystemShapeType.Sphere;
            shape.radius = .28f;
            var emission = particles.emission;
            emission.rateOverTime = 32;
            var fade = particles.colorOverLifetime;
            fade.enabled = true;
            var opacity = new Gradient();
            opacity.SetKeys(
                new[] { new GradientColorKey(Color.white, 0f), new GradientColorKey(Color.white, 1f) },
                new[] { new GradientAlphaKey(0f, 0f), new GradientAlphaKey(1f, .3f), new GradientAlphaKey(0f, 1f) });
            fade.color = opacity;
            var noise = particles.noise;
            noise.enabled = true;
            noise.strength = .32f;
            particles.GetComponent<ParticleSystemRenderer>().sharedMaterial = shadow;

            Vector3 focus = stage.transform.position;
            cameraHost=new GameObject("Echo third-person camera");var view=cameraHost.AddComponent<Camera>();view.CopyFrom(eyes);view.tag="Untagged";view.cullingMask&=~((1<<30)|(1<<31));view.fieldOfView=65;view.nearClipPlane=.04f;view.useOcclusionCulling=false;
            view.GetUniversalAdditionalCameraData().cameraStack.Clear();
            Vector3 offset = Vector3.ClampMagnitude(eyes.transform.position - focus, 2.6f * scale);
            Vector3 side = eyes.transform.right * (.75f * scale);
            Vector3 direction = (offset + side).normalized;
            float distance = Mathf.Max(.55f * scale, offset.magnitude);
            if (Physics.SphereCast(focus, .06f * scale, direction, out var hit, distance, view.cullingMask, QueryTriggerInteraction.Ignore))
                distance = Mathf.Max(.12f * scale, hit.distance - .08f * scale);
            view.transform.position = focus + direction * distance;
            view.transform.LookAt(focus);
            texture=new RenderTexture(1280,720,24);texture.Create();view.targetTexture=texture;
            screen=new GameObject("Echo memory view",typeof(Canvas),typeof(CanvasScaler));var canvas=screen.GetComponent<Canvas>();canvas.renderMode=RenderMode.ScreenSpaceOverlay;canvas.sortingOrder=24000;
            var scaler=screen.GetComponent<CanvasScaler>();scaler.uiScaleMode=CanvasScaler.ScaleMode.ScaleWithScreenSize;scaler.referenceResolution=new Vector2(1920,1080);
            var picture=new GameObject("Memory",typeof(RectTransform),typeof(RawImage));picture.transform.SetParent(screen.transform,false);var image=picture.GetComponent<RawImage>();image.texture=texture;image.raycastTarget=false;Stretch(image.rectTransform);
            var label=new GameObject("Recollection subtitle",typeof(RectTransform),typeof(TextMeshProUGUI));label.transform.SetParent(screen.transform,false);var text=label.GetComponent<TMP_Text>();text.text="<size=20>RECUERDO · ESC para omitir</size>\n"+subtitle;text.fontSize=28 * PlayerPrefs.GetFloat(PlayerAssistanceSettings.SubtitleSize, 1f);text.alignment=TextAlignmentOptions.Bottom;text.color=Color.white;text.outlineWidth=.25f;text.raycastTarget=false;
            var rect=text.rectTransform;rect.anchorMin=new Vector2(.1f,.04f);rect.anchorMax=new Vector2(.9f,.24f);rect.offsetMin=rect.offsetMax=Vector2.zero;
            const float duration = 8f;
            float elapsed=0;
            while(elapsed<duration)
            {
                if(Keyboard.current!=null && Keyboard.current.escapeKey.wasPressedThisFrame) break;
                elapsed+=Time.unscaledDeltaTime;
                yield return null;
            }
            GameTelemetry.Record("echo_ended",echoId,context:elapsed<duration ? "skipped":"finished");
            Cleanup();
        }
        private static void Stretch(RectTransform rect) {rect.anchorMin=Vector2.zero;rect.anchorMax=Vector2.one;rect.offsetMin=rect.offsetMax=Vector2.zero;}
        private void Cleanup()
        {
            IsPlaying=false;finishedFrame=Time.frameCount;
            if(cameraHost!=null) {cameraHost.GetComponent<Camera>().targetTexture=null;Destroy(cameraHost);}
            if(screen!=null) Destroy(screen);if(stage!=null) Destroy(stage);if(shadow!=null) Destroy(shadow);
            if(texture!=null) {texture.Release();Destroy(texture);}
            cameraHost=screen=stage=null;texture=null;shadow=null;
        }
        private void OnDisable() {StopAllCoroutines();Cleanup();}
        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)] private static void Reset() {IsPlaying=false;finishedFrame=-1;}
    }
}

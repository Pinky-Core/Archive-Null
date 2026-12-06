using System.Collections;
using UnityEngine;
using UnityEngine.UI;

namespace ArchiveNull.UI
{
    public sealed class MenuButtonFeedback : MonoBehaviour
    {
        private static AudioSource source;
        private static AudioClip click;
        private Coroutine animationRoutine;
        private Vector3 defaultScale;

        public static void Attach(Button button)
        {
            var feedback = button.gameObject.AddComponent<MenuButtonFeedback>();
            feedback.defaultScale = button.transform.localScale;
            button.onClick.AddListener(feedback.Play);
        }

        private void Play()
        {
            PlayClick();
            if (!isActiveAndEnabled) return;
            if (animationRoutine != null) StopCoroutine(animationRoutine);
            animationRoutine = StartCoroutine(Pulse());
        }

        private IEnumerator Pulse()
        {
            const float duration = .12f;
            for (float elapsed = 0f; elapsed < duration; elapsed += Time.unscaledDeltaTime)
            {
                transform.localScale = defaultScale * Mathf.Lerp(.97f, 1f, elapsed / duration);
                yield return null;
            }
            transform.localScale = defaultScale;
            animationRoutine = null;
        }

        private void OnDisable()
        {
            if (animationRoutine == null) return;
            StopCoroutine(animationRoutine);
            animationRoutine = null;
            transform.localScale = defaultScale;
        }

        private static void PlayClick()
        {
            float volume = GlobalPauseMenu.EffectsVolume;
            if (volume <= 0f) return;
            if (source == null)
            {
                Camera view = Camera.main;
                if (view == null) return;
                source = view.gameObject.AddComponent<AudioSource>();
                source.playOnAwake = false;
                source.ignoreListenerPause = true;
            }
            if (click == null)
            {
                const int sampleRate = 22050;
                var samples = new float[1323];
                for (int i = 0; i < samples.Length; i++)
                {
                    float t = i / (float)sampleRate;
                    samples[i] = Mathf.Sin(2f * Mathf.PI * 630f * t) * Mathf.Exp(-95f * t) * Mathf.Min(1f, i / 32f);
                }
                click = AudioClip.Create("Menu confirmation", samples.Length, 1, sampleRate, false);
                click.SetData(samples, 0);
            }
            source.PlayOneShot(click, .075f * volume);
        }
    }
}

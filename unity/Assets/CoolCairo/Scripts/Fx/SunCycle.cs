using UnityEngine;

namespace CoolCairo
{
    // The sun swings slowly across the afternoon sky, so building shading drifts like on a
    // real summer day. Purely visual: the temperatures are satellite medians, not time of day.
    public class SunCycle : MonoBehaviour
    {
        [SerializeField] float elevation = 55f;
        [SerializeField] float fromAzimuth = 110f, toAzimuth = 230f;
        [SerializeField] float secondsPerSwing = 90f;

        // Shade by hour (v1.12): hold the sun at a real position (elevation, compass azimuth of the
        // sun), so lit and shaded walls match the shade map; Release() returns to the slow swing.
        bool _held;
        public bool Held => _held;

        public void Hold(float sunElevation, float sunAzimuth)
        {
            _held = true;
            // The light shines away from the sun: its rotation points to azimuth + 180.
            transform.rotation = Quaternion.Euler(sunElevation, sunAzimuth + 180f, 0f);
        }

        public void Release() => _held = false;

        void Update()
        {
            if (_held) return;
            float t = 0.5f - 0.5f * Mathf.Cos(Time.time * Mathf.PI / secondsPerSwing);   // ease back and forth
            float azimuth = Mathf.Lerp(fromAzimuth, toAzimuth, t);
            // Lower sun at the ends of the swing, highest in the middle.
            float height = elevation - 12f * Mathf.Abs(t - 0.5f) * 2f;
            transform.rotation = Quaternion.Euler(height, azimuth, 0f);
        }
    }
}

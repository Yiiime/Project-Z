using UnityEngine;

namespace Seabreeze
{
    public class FollowCamera : MonoBehaviour
    {
        public Transform target;
        public float minX = -16, maxX = 16, baseY = 3.75f;
        float velocity;
        float trackedX;
        bool hasTrackedX;
        Camera cam;
        void Awake()
        {
            cam = GetComponent<Camera>();
        }

        public void Snap()
        {
            if (target == null)
                return;
            trackedX = Constrain(target.position.x);
            hasTrackedX = true;
            transform.position = new Vector3(trackedX, baseY, -10);
            velocity = 0;
        }

        float Constrain(float x)
        {
            float half = cam.orthographicSize * cam.aspect;
            return maxX - minX <= half * 2 ? (minX + maxX) / 2 : Mathf.Clamp(x, minX + half, maxX - half);
        }

        void LateUpdate()
        {
            if (target == null)
                return;
            if (!hasTrackedX)
            {
                trackedX = transform.position.x;
                hasTrackedX = true;
            }
            float look = (GameSession.Instance != null && !GameSession.Instance.InputBlocked && !WorldDirector.Instance.IsTransitioning) ? GameInput.Horizontal * .7f : 0;
            trackedX = Mathf.SmoothDamp(trackedX, Constrain(target.position.x + look), ref velocity, .25f);
            Vector2 shake = WorldTensionDirector.Instance != null ? WorldTensionDirector.Instance.CameraShakeOffset : Vector2.zero;
            transform.position = new Vector3(trackedX + shake.x, baseY + shake.y, -10);
        }
    }
}

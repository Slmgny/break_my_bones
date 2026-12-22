using UnityEngine;
using UnityEngine.EventSystems;

namespace BreakMyBones
{
    /// <summary>
    /// Brightens and gently scales an entire Run Upgrade draft card on pointer hover
    /// so clicking anywhere on the card provides clear tactile selection feedback.
    /// </summary>
    public class DraftCardHoverEffect : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        public GameObject hoverOverlay;
        public GameObject hoverOutline;
        public float hoverScale = 1.04f;

        private void OnEnable()
        {
            ApplyHover(false);
        }

        private void OnDisable()
        {
            ApplyHover(false);
        }

        public void OnPointerEnter(PointerEventData eventData)
        {
            ApplyHover(true);
        }

        public void OnPointerExit(PointerEventData eventData)
        {
            ApplyHover(false);
        }

        private void ApplyHover(bool hovered)
        {
            if (hoverOverlay != null) hoverOverlay.SetActive(hovered);
            if (hoverOutline != null) hoverOutline.SetActive(hovered);
            transform.localScale = hovered ? Vector3.one * hoverScale : Vector3.one;
        }
    }
}

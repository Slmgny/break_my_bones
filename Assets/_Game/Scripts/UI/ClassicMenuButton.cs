using TMPro;
using UnityEngine;
using UnityEngine.EventSystems;

namespace BreakMyBones
{
    /// <summary>
    /// Classic monochrome text menu button: muted bone-white at rest, bright white with
    /// a subtle scale bump and leading '>' indicator on pointer hover.
    /// </summary>
    public class ClassicMenuButton : MonoBehaviour, IPointerEnterHandler, IPointerExitHandler
    {
        public TextMeshProUGUI label;
        public string baseText;
        public Color normalColor = new Color(0.72f, 0.70f, 0.65f, 1f);
        public Color hoverColor = Color.white;
        public float hoverScale = 1.08f;

        private void OnEnable()
        {
            ApplyVisual(hovered: false);
        }

        private void OnDisable()
        {
            ApplyVisual(hovered: false);
        }

        public void OnPointerEnter(PointerEventData eventData)
        {
            ApplyVisual(hovered: true);
        }

        public void OnPointerExit(PointerEventData eventData)
        {
            ApplyVisual(hovered: false);
        }

        private void ApplyVisual(bool hovered)
        {
            if (label != null)
            {
                label.text = hovered ? $"> {baseText}" : baseText;
                label.color = hovered ? hoverColor : normalColor;
            }
            transform.localScale = hovered ? Vector3.one * hoverScale : Vector3.one;
        }
    }
}

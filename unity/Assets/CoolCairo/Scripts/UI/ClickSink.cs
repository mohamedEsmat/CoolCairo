using UnityEngine;
using UnityEngine.EventSystems;

namespace CoolCairo
{
    // Swallows clicks so they do not bubble to a parent's handler (a modal backdrop's close).
    public class ClickSink : MonoBehaviour, IPointerClickHandler
    {
        public void OnPointerClick(PointerEventData e) { }
    }
}

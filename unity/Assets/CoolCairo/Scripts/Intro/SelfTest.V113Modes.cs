using System.Collections;
using System.IO;
using UnityEngine;

namespace CoolCairo
{
    // Self-test checks for the start question, the leave popups and dragging the map.
    public partial class SelfTest
    {
        void StartQuestion(IntroController intro)
        {
            Check("modes: the app opens asking what to do", intro.Choosing && AppModes.Current == AppMode.Explore);
            intro.AskExit(true);
            Check("popup: EXIT on the globe asks first", intro.AskingExit);
            intro.AskExit(false);
            intro.ChooseMode(AppMode.Explore);
            Check("modes: 'Explore a city' opens the globe", !intro.Choosing && intro.ReadyForInput);
        }

        // GLOBE asks first; this says yes.
        void LeaveForGlobe()
        {
            Button(HudStyle.GlobeButton).onClick.Invoke();
            Button(ConfirmPopup.YesName).onClick.Invoke();
        }

        IEnumerator ConfirmAndDrag(DistrictView d)
        {
            var popup = FindFirstObjectByType<ConfirmPopup>();
            foreach (var (button, title) in new[] { (HudStyle.ExitButton, ConfirmPopup.ExitTitle), (HudStyle.GlobeButton, "Go back to the globe?") })
            {
                Button(button).onClick.Invoke();
                bool asked = popup.Open && Text(ConfirmPopup.TitleName) == title;
                Button(ConfirmPopup.NoName).onClick.Invoke();
                Check($"popup: {button} asks first, and 'stay' closes the question", asked && !popup.Open, Text(ConfirmPopup.BodyName));
            }
            var dock = FindFirstObjectByType<GameDock>();
            var open = dock.Shown;
            dock.Show(null);
            OrbitCamera.DragMoves = true;
            dock.Show(GameDock.Panel.Paint);
            bool paints = !OrbitCamera.DragMoves;
            dock.Show(null);
            bool back = OrbitCamera.DragMoves;
            Button(GameDock.DragName).onClick.Invoke();
            bool switched = !OrbitCamera.DragMoves;
            Button(GameDock.DragName).onClick.Invoke();
            Check("drag: the mouse moves the map, paints while PAINT is open, and the dock button switches it",
                  paints && back && switched && OrbitCamera.DragMoves, $"{paints} {back} {switched}");
            dock.Show(open);

            var cam = FindFirstObjectByType<OrbitCamera>();
            var target = cam.Target;
            float yaw = cam.Yaw, pitch = cam.Pitch, dist = cam.Distance;
            var from = new Vector3(Screen.width * 0.5f, Screen.height * 0.5f);
            var to = from + new Vector3(Screen.width * 0.05f, -Screen.height * 0.04f);
            cam.SetView(d.Data.BlockCentre(12 * d.Data.cols + 12), yaw, pitch, 700f);
            var start = cam.Target;
            var grabbed = cam.GroundAt(from).Value;
            cam.DragTo(grabbed, to);
            float off = (cam.GroundAt(to).Value - grabbed).magnitude, moved = (cam.Target - start).magnitude;
            Check("drag: the point that was grabbed stays under the mouse", off < 1f && moved > 20f, $"{off:0.00} m off, moved {moved:0} m");
            for (int i = 0; i < 100; i++) cam.DragTo(cam.GroundAt(from).Value, to);
            float w = d.Data.cols * d.Data.blockSize, h = d.Data.rows * d.Data.blockSize;
            Check("drag: the map cannot be dragged out of sight",
                  cam.Target.x >= 0 && cam.Target.x <= w && cam.Target.z >= 0 && cam.Target.z <= h, $"{cam.Target}");
            cam.SetView(target, yaw, pitch, dist);
            yield return null;
        }

        // "Review a plan" goes straight into Plan Review; leaving asks again what to do.
        IEnumerator ReviewFromTheStart()
        {
            LeaveForGlobe();
            IntroController intro = null;
            float waited = 0f;
            while (((intro = FindFirstObjectByType<IntroController>()) == null || !intro.ReadyForInput) && waited < 20f)
            { waited += Time.unscaledDeltaTime; yield return null; }
            intro.ChooseMode(AppMode.Review);
            for (int i = 0; i < 5; i++) yield return null;
            intro.SkipIntro();
            PlanReview review = null;
            waited = 0f;
            while (((review = FindFirstObjectByType<PlanReview>()) == null || !review.Running) && waited < 60f)
            { waited += Time.unscaledDeltaTime; yield return null; }
            bool running = review != null && review.Running;
            Check("modes: 'Review a plan' opens New Cairo with Plan Review running and the mouse drawing",
                  running && FindFirstObjectByType<DistrictView>().Data.name == "New Cairo" && !OrbitCamera.DragMoves, $"{waited:0} s");
            if (!running) yield break;
            review.OpenDrawing(Path.Combine(PlanReview.DrawingsFolder, "Example_compound.dxf"));
            Check("modes: with a masterplan open it is scored and the mouse moves the map", OrbitCamera.DragMoves && review.Result != null);
            Button(HudStyle.GlobeButton).onClick.Invoke();
            Check("popup: leaving Plan Review says the compound will be cleared",
                  Text(ConfirmPopup.BodyName).Contains("will be cleared"), Text(ConfirmPopup.BodyName));
            Button(ConfirmPopup.YesName).onClick.Invoke();
            waited = 0f;
            while (((intro = FindFirstObjectByType<IntroController>()) == null || !intro.ReadyForInput) && waited < 20f)
            { waited += Time.unscaledDeltaTime; yield return null; }
            Check("modes: back on the globe it asks again what to do", intro != null && intro.Choosing);
        }
    }
}

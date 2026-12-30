using Windows.UI.Input.Spatial;

namespace HololensHermes.Common
{
    /// <summary>
    /// Tracks spatial press, held-update, and release events so holograms can be
    /// dragged with a hand/controller. Poll-style methods are safe to call from
    /// the render loop.
    /// </summary>
    public class SpatialInputHandler
    {
        private SpatialInteractionManager interactionManager;
        private SpatialInteractionSourceState pressedState;
        private SpatialInteractionSourceState updatedState;
        private bool released;

        public SpatialInputHandler()
        {
            interactionManager = SpatialInteractionManager.GetForCurrentView();
            interactionManager.SourcePressed += OnSourcePressed;
            interactionManager.SourceUpdated += OnSourceUpdated;
            interactionManager.SourceReleased += OnSourceReleased;
        }

        /// <summary>Returns the press state and clears it (one-shot).</summary>
        public SpatialInteractionSourceState CheckForInput()
        {
            var state = pressedState;
            pressedState = null;
            return state;
        }

        /// <summary>Latest held-input state; not consumed. Null when no interaction is active.</summary>
        public SpatialInteractionSourceState CheckForUpdate() => updatedState;

        /// <summary>True once when SourceReleased fires, then false until the next release.</summary>
        public bool CheckForRelease()
        {
            var result = released;
            released = false;
            return result;
        }

        private void OnSourcePressed(SpatialInteractionManager sender, SpatialInteractionSourceEventArgs args)
        {
            pressedState = args.State;
            updatedState = args.State;
        }

        private void OnSourceUpdated(SpatialInteractionManager sender, SpatialInteractionSourceEventArgs args)
        {
            updatedState = args.State;
        }

        private void OnSourceReleased(SpatialInteractionManager sender, SpatialInteractionSourceEventArgs args)
        {
            released = true;
            updatedState = null;
        }
    }
}
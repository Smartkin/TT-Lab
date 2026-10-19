using Twinsanity.TwinsanityInterchange.Interfaces.Items.RM.Layout;

namespace Twinsanity.TwinsanityInterchange.Common.CameraSubtypes
{
    /// <summary>
    /// A camera at the end of an arm going along a spline (0x1C09, no data has one): its read only takes the subtype's own values, nothing
    /// gives it its spline or the rotation keys turning its arm
    /// </summary>
    public class SplineArmCamera : CameraSubBase
    {
        public SplineArmCamera()
        {
        }

        public override ITwinCamera.CameraType GetCameraType()
        {
            return ITwinCamera.CameraType.SplineArmCamera;
        }
    }
}

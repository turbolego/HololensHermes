using System;

using HololensHermes.Models;
using HololensHermes.Services;

namespace HololensHermes.Services
{
    /// <summary>
    /// Keeps the last room-map package on device so a later model can be placed
    /// against the scanned geometry. The room map is also sent to Telegram; this
    /// store is intentionally separate so a failed upload cannot lose placement data.
    /// </summary>
    public sealed class RoomMapStore
    {
        private HologramPackage _roomMap;

        public HologramPackage Package => _roomMap;
        public bool HasPackage => _roomMap != null;
        public bool IsComplete => _roomMap != null && _roomMap.IsComplete;

        public bool TrySetPackage(HologramPackage package, string expectedFrameId = null)
        {
            if (package == null || !package.IsRoomMap) return false;
            if (expectedFrameId != null && package.FrameId != expectedFrameId) return false;
            _roomMap = package;
            return true;
        }

        public bool TrySetPackage(byte[] packageBytes, string expectedFrameId = null)
        {
            try
            {
                var package = HologramPackageReader.Read(packageBytes);
                return TrySetPackage(package, expectedFrameId);
            }
            catch (Exception)
            {
                // An invalid or non-room-map attachment must not disturb the app.
                return false;
            }
        }

        public void Clear()
        {
            _roomMap = null;
        }
    }
}
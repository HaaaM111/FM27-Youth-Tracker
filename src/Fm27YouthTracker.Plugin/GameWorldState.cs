using FM.UI;
using SI.Core;
using UnityEngine.SceneManagement;

namespace Fm27YouthTracker.Plugin;

internal static class GameWorldState
{
    public static bool IsActive()
    {
        try
        {
            if (!LoadingScreenManager.Exists() || LoadingScreenManager.Instance.IsScreenOpen())
                return false;

            var manager = MultiplayerManager.Instance;
            if (manager is null || manager.GameState is not (GameState.GameWorld or GameState.Match))
                return false;

            return SceneManager.GetActiveScene().isLoaded;
        }
        catch
        {
            // Game services can be unavailable while scenes are changing.
            return false;
        }
    }
}

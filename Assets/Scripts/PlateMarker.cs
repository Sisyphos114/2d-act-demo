using UnityEngine;

/// <summary>
/// 分区台面标记：只做编辑器里看得见的标签（区域名 / 地形 / 该放哪些怪 / x 区间），
/// 不参与任何运行逻辑。由 <c>Tools/测试场/1 - 分区平台与桥</c> 自动挂在 TestPlates 下。
///
/// 用途：在 Hierarchy 里点一下就知道这块台面是干什么的，选中还能在 Scene 视图看到范围线，
/// 不用再靠数坐标。
/// </summary>
public class PlateMarker : MonoBehaviour
{
    public string biome = "";
    public string purpose = "";
    public int x0;
    public int x1;

    private void OnDrawGizmos()
    {
        Gizmos.color = new Color(0.2f, 0.9f, 1f, 0.9f);
        float y = 1f;
        Gizmos.DrawLine(new Vector3(x0, y), new Vector3(x1 + 1f, y));
        Gizmos.DrawLine(new Vector3(x0, y - 1.2f), new Vector3(x0, y + 1.2f));
        Gizmos.DrawLine(new Vector3(x1 + 1f, y - 1.2f), new Vector3(x1 + 1f, y + 1.2f));
    }
}

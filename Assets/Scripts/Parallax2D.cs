using UnityEngine;
public class Parallax2D : MonoBehaviour
{
    [Header("视差系数，0=完全不动，1=和相机同步移动")]
    public float parallaxFactor;
    private Transform mainCam;
    private float startX;

    void Start()
    {
        mainCam = Camera.main.transform;
        startX = transform.position.x;
    }

    void LateUpdate()
    {
        // 只做基础视差位移，无循环、无克隆、无瞬移
        float deltaCamX = mainCam.position.x - mainCam.transform.position.x;
        float travelX = mainCam.position.x * parallaxFactor;
        transform.position = new Vector3(startX + travelX, transform.position.y, transform.position.z);
    }
}

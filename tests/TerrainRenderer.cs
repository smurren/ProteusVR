namespace Tianxia.Drawing
{
    public sealed class TerrainRenderer
    {
        public float Total;

        public void CameraStartRender(float farDist)
        {
            Total += farDist;
        }
    }
}

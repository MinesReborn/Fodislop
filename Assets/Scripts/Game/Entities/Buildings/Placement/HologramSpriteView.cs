#nullable enable

using Kern.World;
using UnityEngine;
using UnityEngine.Rendering;

namespace Kern.Game.Entities.Buildings.Placement
{
    /// <summary>
    /// Спрайт-голограмма здания: зелёный полупрозрачный арт поверх всего мира.
    /// Спрайт создаётся из серверной текстуры с PPU = CELL_SIZE; позиция —
    /// центр якорной клетки плюс смещение контента для чётных зданий
    /// (<see cref="PlacementHologramController.GetArtOffset"/>).
    /// </summary>
    public sealed class HologramSpriteView : MonoBehaviour
    {
        private SpriteRenderer? _renderer;
        private Material? _material;
        private Sprite? _sprite;

        public void EnsureView()
        {
            if (_renderer != null)
            {
                return;
            }

            _renderer = gameObject.AddComponent<SpriteRenderer>();
            Shader shader = Shader.Find("Sprites/Default");
            if (shader != null)
            {
                _material = new Material(shader);
                _renderer.sharedMaterial = _material;
            }

            _renderer.sortingOrder = RenderingConstants.HOLOGRAM_SPRITE_SORTING_ORDER;
            _renderer.shadowCastingMode = ShadowCastingMode.Off;
            _renderer.receiveShadows = false;
            gameObject.SetActive(false);
        }

        public void Show(Sprite sprite, Vector3 position, float alpha)
        {
            EnsureView();
            if (_renderer == null)
            {
                return;
            }

            if (_sprite != sprite)
            {
                _sprite = sprite;
                _renderer.sprite = sprite;
            }

            transform.position = position;
            Color color = Color.white;
            color.a = alpha;
            _renderer.color = color;
            gameObject.SetActive(true);
        }

        public void Hide()
        {
            if (gameObject.activeSelf)
            {
                gameObject.SetActive(false);
            }
        }

        private void OnDestroy()
        {
            // Спрайтом владеет кэш контроллера, текстура — конвейер ассетов;
            // вью уничтожает только свой материал.
            if (_material != null)
            {
                Destroy(_material);
            }
        }
    }
}

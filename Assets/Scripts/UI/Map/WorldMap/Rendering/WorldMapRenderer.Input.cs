#nullable enable

using System;
using Kern.Core.Interfaces;
using UnityEngine.UIElements;
using Kern.Player.Interfaces;
using UnityEngine;

namespace Kern.UI.Map
{
    internal sealed class WorldMapInputDispatcher
    {
        private readonly MapInteractionController _interaction;
        private readonly WorldMapPanel _panel;
        private readonly MapTextureController _textureController;
        private readonly Action _clampViewCenter;
        private readonly Action _requestRender;
        private readonly MapPinchGesture _pinch = new();
        private Action<Vector2Int>? _markPlaced;
        private Action<Vector2, Vector2Int>? _contextMenu;

        public WorldMapInputDispatcher(
            MapInteractionController interaction,
            WorldMapPanel panel,
            MapTextureController textureController,
            Action clampViewCenter,
            Action requestRender)
        {
            _interaction = interaction;
            _panel = panel;
            _textureController = textureController;
            _clampViewCenter = clampViewCenter;
            _requestRender = requestRender;
        }

        public void HandleWheel(
            WheelEvent evt,
            float maxCellsPerPixel,
            ref float cellsPerPixel,
            ref float viewCenterX,
            ref float viewCenterY)
        {
            bool renderRequested = false;
            _interaction.HandleMouseScroll(
                _panel.Overlay,
                _panel.Image,
                evt.delta.y,
                evt.mousePosition,
                _textureController.TexWidth,
                _textureController.TexHeight,
                maxCellsPerPixel,
                ref cellsPerPixel,
                ref viewCenterX,
                ref viewCenterY,
                ref renderRequested,
                _clampViewCenter);

            if (renderRequested)
            {
                _requestRender();
            }
        }

        // Масштаб кнопкой: как колесо, с якорем в центре карты
        public void HandleZoomStep(
            float delta,
            float maxCellsPerPixel,
            ref float cellsPerPixel,
            ref float viewCenterX,
            ref float viewCenterY)
        {
            if (_panel.Image == null)
            {
                return;
            }

            bool renderRequested = false;
            _interaction.HandleMouseScroll(
                _panel.Overlay,
                _panel.Image,
                delta,
                _panel.Image.worldBound.center,
                _textureController.TexWidth,
                _textureController.TexHeight,
                maxCellsPerPixel,
                ref cellsPerPixel,
                ref viewCenterX,
                ref viewCenterY,
                ref renderRequested,
                _clampViewCenter);

            if (renderRequested)
            {
                _requestRender();
            }
        }

        public void HandleClick(
            ClickEvent evt,
            float viewCenterX,
            float viewCenterY,
            float cellsPerPixel,
            IClickPathWalker? pathWalker)
        {
            Image? image = _panel.Image;
            if (evt.button != 0 || _interaction.WasDragging || image == null ||
                _panel.IsPinTarget(evt.target as VisualElement))
            {
                return;
            }

            Rect rect = image.contentRect;
            Vector2 local = new(evt.localPosition.x, evt.localPosition.y);
            if (rect.width <= 0f || rect.height <= 0f || !rect.Contains(local))
            {
                return;
            }

            float pixelX = (local.x - rect.x) / rect.width * _textureController.TexWidth;
            float pixelY = (local.y - rect.y) / rect.height * _textureController.TexHeight;
            Vector2 server = MapProjection.MapPixelToServer(
                pixelX,
                pixelY,
                viewCenterX,
                viewCenterY,
                cellsPerPixel,
                _textureController.TexWidth,
                _textureController.TexHeight);
            var cell = new Vector2Int(Mathf.FloorToInt(server.x), Mathf.FloorToInt(server.y));
            if (_panel.IsMarking)
            {
                _markPlaced?.Invoke(cell);
                return;
            }

            pathWalker?.TryStartPath(cell);
        }

        /// <summary>Клик по карте в режиме установки ставит метку на клетку (вместо приказа движения).</summary>
        public void SetMarkPlacement(Action<Vector2Int>? markPlaced) => _markPlaced = markPlaced;

        /// <summary>Правая кнопка по клетке: меню у курсора. Аргументы — точка корня окна карты и клетка.</summary>
        public void SetContextMenu(Action<Vector2, Vector2Int>? contextMenu) => _contextMenu = contextMenu;

        // Правая кнопка не начинает драг (HandlePointerDown принимает только левую). Нажатие и
        // отпускание ловятся прямо полем карты, по захвату указателя, — без участия ClickEvent.
        // Меню открывается, только если кнопка отпущена на месте: сдвиг курсора — не клик.
        private const float RightClickSlop = 5f;
        private bool _rightDown;
        private int _rightPointerId;
        // Позиция события — Vector3 (координаты панели); в Vector2 переводится при использовании
        private Vector3 _rightDownPosition;

        public void HandlePointerDown(PointerDownEvent evt)
        {
            if (evt.button == 1)
            {
                _rightDown = true;
                _rightPointerId = evt.pointerId;
                _rightDownPosition = evt.position;
                _panel.Image?.CapturePointer(evt.pointerId);
                return;
            }

            if (_panel.IsPinTarget(evt.target as VisualElement))
            {
                // Пин сам ловит нажатие и захват указателя; драг карты с пина не начинается.
                return;
            }

            if (_panel.Image != null && _pinch.Down(evt, _panel.Image))
            {
                _interaction.CancelDragForPinch();
                evt.StopPropagation();
                return;
            }

            _interaction.HandlePointerDown(evt, _panel.Image);
        }

        public void HandlePointerUp(PointerUpEvent evt)
        {
            if (evt.button == 1)
            {
                bool wasDown = _rightDown && evt.pointerId == _rightPointerId;
                _rightDown = false;
                Image? image = _panel.Image;
                if (wasDown && image != null)
                {
                    if (image.HasPointerCapture(evt.pointerId))
                    {
                        image.ReleasePointer(evt.pointerId);
                    }

                    Vector2 released = evt.position;
                    float travelled = (evt.position - _rightDownPosition).sqrMagnitude;
                    if (travelled <= RightClickSlop * RightClickSlop && image.worldBound.Contains(released))
                    {
                        OpenContextMenu(image, released);
                    }
                }

                return;
            }

            _pinch.Up(evt, _panel.Image);
            _interaction.HandlePointerUp(evt, _panel.Image);
        }

        private void OpenContextMenu(Image image, Vector2 panelPosition)
        {
            // Клик мимо открытого меню закрывает его (ловушка меню); повторно не открываем.
            VisualElement? overlay = _panel.Overlay;
            if (_panel.IsMenuOpen || overlay == null)
            {
                return;
            }

            // Точка курсора в координатах поля карты; меню живёт в корне окна — якорь в его координатах.
            Vector2 local = panelPosition - new Vector2(image.worldBound.xMin, image.worldBound.yMin);
            Vector2Int? cell = _panel.CellAt(local);
            if (cell == null)
            {
                return;
            }

            Vector2 menuAnchor = panelPosition - new Vector2(overlay.worldBound.xMin, overlay.worldBound.yMin);
            _contextMenu?.Invoke(menuAnchor, cell.Value);
        }

        public void HandlePointerMove(
            PointerMoveEvent evt,
            float maxCellsPerPixel,
            ref float cellsPerPixel,
            float dragSpeed,
            ref float viewCenterX,
            ref float viewCenterY,
            ref bool followPlayer)
        {
            bool renderRequested = false;
            if (_pinch.Move(evt, out float wheelDelta, out UnityEngine.Vector2 center) && _pinch.IsPinching)
            {
                _interaction.HandleMouseScroll(
                    _panel.Overlay,
                    _panel.Image,
                    wheelDelta,
                    center,
                    _textureController.TexWidth,
                    _textureController.TexHeight,
                    maxCellsPerPixel,
                    ref cellsPerPixel,
                    ref viewCenterX,
                    ref viewCenterY,
                    ref renderRequested,
                    _clampViewCenter);
                followPlayer = false;
                if (renderRequested)
                {
                    _requestRender();
                }

                evt.StopPropagation();
                return;
            }

            _interaction.HandlePointerMove(
                evt,
                _panel.Image,
                _textureController.TexWidth,
                _textureController.TexHeight,
                cellsPerPixel,
                dragSpeed,
                ref viewCenterX,
                ref viewCenterY,
                ref followPlayer,
                ref renderRequested,
                _clampViewCenter);

            if (renderRequested)
            {
                _requestRender();
            }
        }

        public void Reset()
        {
            if (_rightDown && _panel.Image is { } image && image.HasPointerCapture(_rightPointerId))
            {
                image.ReleasePointer(_rightPointerId);
            }

            _rightDown = false;
            _pinch.Reset(_panel.Image);
            _interaction.Reset(_panel.Image);
        }
    }
}

using StarGrid.Core;
using UnityEngine;
using UnityEngine.EventSystems;

namespace StarGrid.UI
{
    public sealed partial class UnitSlotView
    {
        public void OnPointerEnter(PointerEventData eventData)
        {
            if (_dragEnabled)
            {
                DragPointerEntered?.Invoke(this);
            }

            if (_boundUnit != null && eventData != null)
            {
                Hovered?.Invoke(this, eventData.position);
            }
        }

        public void OnPointerExit(PointerEventData eventData)
        {
            if (_dragEnabled)
            {
                DragPointerExited?.Invoke(this);
            }

            HoverExited?.Invoke(this);
        }

        public void OnBeginDrag(PointerEventData eventData)
        {
            if (!_dragEnabled
                || _boundUnit == null
                || eventData == null
                || eventData.button != PointerEventData.InputButton.Left)
            {
                return;
            }

            _isDragging = true;
            _suppressClickUntilFrame = Time.frameCount + 1;
            RefreshVisualState();
            DragStarted?.Invoke(this, eventData);
        }

        public void OnDrag(PointerEventData eventData)
        {
            if (!_isDragging)
            {
                return;
            }

            _suppressClickUntilFrame = Time.frameCount + 1;
            Dragging?.Invoke(this, eventData);
        }

        public void OnEndDrag(PointerEventData eventData)
        {
            if (!_isDragging)
            {
                return;
            }

            _isDragging = false;
            _suppressClickUntilFrame = Time.frameCount;
            RefreshVisualState();
            DragEnded?.Invoke(this, eventData);
        }

        public void OnDrop(PointerEventData eventData)
        {
            if (!_dragEnabled)
            {
                return;
            }

            DroppedOnSlot?.Invoke(this, eventData);
        }

        private void HandleSlotClicked()
        {
            if (_isDragging || Time.frameCount <= _suppressClickUntilFrame)
            {
                return;
            }

            Clicked?.Invoke(this);
        }

        private void HandleUnitHpChanged(ICharacterBase unit, int previousHp, int currentHp)
        {
            if (_replayMode || unit != _boundUnit)
            {
                return;
            }

            _displayHp = currentHp;
            _displayMaxHp = unit.MaxHp;
            _displayAlive = unit.IsAlive && currentHp > 0;
            RefreshVisualState();
        }

        private void HandleUnitDied(ICharacterBase unit)
        {
            if (_replayMode || unit != _boundUnit)
            {
                return;
            }

            _displayHp = 0;
            _displayShield = 0;
            _displayMaxShield = 0;
            _displayAlive = false;
            _isActing = false;
            _isTargetHighlighted = false;
            RefreshVisualState();
        }

        private void HandleUnitShieldChanged(ICharacterBase unit, int previousShield, int currentShield)
        {
            if (_replayMode || unit != _boundUnit)
            {
                return;
            }

            _displayShield = _displayAlive ? Mathf.Max(0, currentShield) : 0;
            _displayMaxShield = _displayShield > 0
                ? Mathf.Max(_displayShield, unit.MaxShield)
                : 0;
            RefreshVisualState();
        }

        private void HandleUnitTurnStarted(ICharacterBase unit)
        {
            if (_replayMode || unit != _boundUnit)
            {
                return;
            }

            SetActingHighlight(true);
        }

        private void HandleUnitTurnEnded(ICharacterBase unit)
        {
            if (_replayMode || unit != _boundUnit)
            {
                return;
            }

            SetActingHighlight(false);
        }

        private void HandleUnitSlotChanged(ICharacterBase unit, int previousSlot, int currentSlot)
        {
            if (_replayMode || unit != _boundUnit)
            {
                return;
            }

            RefreshVisualState();
        }

        private void HandleUnitElementAttachmentChanged(ICharacterBase unit, ElementType previousElement, ElementType currentElement)
        {
            if (_replayMode || unit != _boundUnit)
            {
                return;
            }

            RefreshVisualState();
        }

        private void HandleUnitFreezeStateChanged(ICharacterBase unit, bool isFrozen)
        {
            if (_replayMode || unit != _boundUnit)
            {
                return;
            }

            RefreshVisualState();
        }

        private void HandleUnitBurningStateChanged(ICharacterBase unit, bool isBurning)
        {
            if (_replayMode || unit != _boundUnit)
            {
                return;
            }

            RefreshVisualState();
        }
    }
}

// 报表画布拖拽：pointermove/pointerup 挂到 document 上，
// 指针移出画布（甚至移出 iframe 的滚动区）也不会中断拖动。
// 之前把事件挂在画布 div 上，指针一离开画布元素就收不到 move、还触发 pointerleave 提前结束，
// 用户的感觉就是「控件拖不动」。
let current = null;

function stop() {
  if (!current) return;
  const { move, up } = current;
  current = null;
  document.removeEventListener('pointermove', move, true);
  document.removeEventListener('pointerup', up, true);
  document.removeEventListener('pointercancel', up, true);
  window.removeEventListener('blur', up);
  document.body.style.removeProperty('user-select');
  document.documentElement.style.removeProperty('cursor');
}

export function beginDrag(dotNetRef) {
  stop();
  const move = (e) => {
    if (!current) return;
    e.preventDefault();
    current.dotNetRef.invokeMethodAsync('OnJsPointerMove', e.clientX, e.clientY);
  };
  const up = () => {
    const ref = current?.dotNetRef;
    stop();
    ref?.invokeMethodAsync('OnJsPointerUp');
  };
  current = { dotNetRef, move, up };
  document.addEventListener('pointermove', move, true);
  document.addEventListener('pointerup', up, true);
  document.addEventListener('pointercancel', up, true);
  window.addEventListener('blur', up);
  document.body.style.userSelect = 'none';
}

export function endDrag() {
  stop();
}

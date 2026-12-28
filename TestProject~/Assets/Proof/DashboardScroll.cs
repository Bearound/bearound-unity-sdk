using System;

namespace BearoundProof
{
    // Canvas units and monotonic seconds keep the gesture independent of screen density.
    internal sealed class DashboardScroll
    {
        const float Decay = 4.5f;
        const float MinSpeed = 16f;
        float _offset, _max, _origin, _start, _sample, _speed;
        double _last;
        bool _pressed;
        public bool Dragging { get; private set; }
        public bool Moving => !_pressed && _speed != 0;

        public float Offset
        {
            get => _offset;
            set => _offset = Math.Max(0, Math.Min(_max, value));
        }
        public float Max
        {
            get => _max;
            set { _max = Math.Max(0, value); Offset = _offset; }
        }

        public void Begin(float y, double now)
        {
            Cancel();
            _pressed = true;
            _origin = y;
            _sample = _start = Offset;
            _last = now;
        }

        public void Move(float y, double now)
        {
            if (!_pressed) return;
            float delta = _origin - y;
            if (!Dragging && Math.Abs(delta) <= 6) return;
            Dragging = true;
            Offset = _start + delta;
            double dt = now - _last;
            if (dt < .002) return;
            float instant = (Offset - _sample) / (float)dt;
            instant = Math.Max(-4200, Math.Min(4200, instant));
            if (instant * _speed < 0 || dt > .1) _speed = 0;
            _speed += (instant - _speed) * (float)(1 - Math.Exp(-dt / .038));
            _last = now;
            _sample = Offset;
        }

        public void Release(double now)
        {
            if (!_pressed) return;
            _pressed = false;
            if (!Dragging || now - _last >= .09 || Math.Abs(_speed) < MinSpeed ||
                (Offset <= 0 && _speed < 0) || (Offset >= Max && _speed > 0)) _speed = 0;
            Dragging = false;
        }

        public void Advance(float seconds)
        {
            if (!Moving || seconds <= 0) return;
            // Integrate exponential decay exactly, including the fractional final frame.
            float next = _speed * (float)Math.Exp(-Decay * seconds);
            bool stopping = Math.Abs(next) <= MinSpeed;
            if (stopping) next = Math.Sign(_speed) * MinSpeed;
            Offset += (_speed - next) / Decay;
            _speed = stopping || Offset <= 0 || Offset >= Max ? 0 : next;
        }

        public void Cancel()
        {
            _pressed = Dragging = false;
            _speed = 0;
        }
    }
}

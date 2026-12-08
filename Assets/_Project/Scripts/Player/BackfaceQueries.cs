using System;
using UnityEngine;

// У серых стен полигон с одной стороны, обычный луч их не видит.
readonly struct BackfaceQueries : IDisposable
{
    readonly bool _previous;

    BackfaceQueries(bool previous)
    {
        _previous = previous;
    }

    public static BackfaceQueries Begin()
    {
        bool previous = Physics.queriesHitBackfaces;
        Physics.queriesHitBackfaces = true;
        return new BackfaceQueries(previous);
    }

    public void Dispose()
    {
        Physics.queriesHitBackfaces = _previous;
    }
}

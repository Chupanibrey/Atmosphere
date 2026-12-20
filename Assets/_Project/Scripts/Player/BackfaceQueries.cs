using System;
using UnityEngine;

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
        // серые стены односторонние, обычный луч их не видит
        Physics.queriesHitBackfaces = true;
        return new BackfaceQueries(previous);
    }

    public void Dispose()
    {
        Physics.queriesHitBackfaces = _previous;
    }
}

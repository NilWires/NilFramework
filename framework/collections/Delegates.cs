namespace System;

public delegate void Action<in T>(T value);
public delegate void Action<in T1, in T2>(T1 first, T2 second);
public delegate void Action<in T1, in T2, in T3>(T1 first, T2 second, T3 third);
public delegate void Action<in T1, in T2, in T3, in T4>(T1 first, T2 second, T3 third, T4 fourth);
public delegate TResult Func<out TResult>();
public delegate TResult Func<in T, out TResult>(T value);
public delegate TResult Func<in T1, in T2, out TResult>(T1 first, T2 second);
public delegate TResult Func<in T1, in T2, in T3, out TResult>(T1 first, T2 second, T3 third);
public delegate TResult Func<in T1, in T2, in T3, in T4, out TResult>(T1 first, T2 second, T3 third, T4 fourth);
public delegate int Comparison<in T>(T left, T right);
public delegate bool Predicate<in T>(T value);
public delegate TOutput Converter<in TInput, out TOutput>(TInput value);
public delegate void EventHandler<TEventArgs>(object? sender, TEventArgs arguments);
public delegate void EventHandler(object? sender, EventArgs arguments);

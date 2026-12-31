@extends('layout')
@section('title', 'Page not found')
@section('content')
    <h1>Page not found</h1>
    <p>There's nothing at this address. <a href="{{ route('home') }}">Go to the home page</a>.</p>
@endsection

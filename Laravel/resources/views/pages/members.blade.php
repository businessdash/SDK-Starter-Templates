{{-- Only customers with a plan get this far: see /members in routes/web.php. --}}
@extends('layout')
@section('title', 'Members')
@section('content')
    <h1>Members</h1>
    <p>Welcome. This page is only for customers with a plan, so thank you for being one.</p>
    <p>You can see, change or cancel your plan on <a href="{{ route('portal') }}">your account</a>.</p>
@endsection

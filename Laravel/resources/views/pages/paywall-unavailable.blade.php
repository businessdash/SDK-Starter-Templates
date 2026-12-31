@extends('layout')
@section('title', 'Please try again')
@section('content')
    <x-paywall-notice :access="$access" />
@endsection

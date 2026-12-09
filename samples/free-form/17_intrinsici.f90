program intrinsici
    implicit none
    integer :: i, k(0:4), g(2, -1:1), none(0)
    real :: x, y, r(3), zero, empty(0)
    double precision :: d
    character(len=6) :: name

    ! matematika u REAL i DOUBLE PRECISION
    x = 2.0
    d = 2.0d0
    print *, sqrt(x), exp(x), log(x), log10(x)
    print *, sin(x), cos(x), tan(x)
    y = 0.5
    print *, asin(y), acos(y), atan(y), atan2(y, -y)
    print *, sinh(y), cosh(y), tanh(y)
    print *, sqrt(d), exp(d), atan2(d, -d)

    ! abs, mod, sign, min, max
    i = -7
    x = -7.5
    zero = 0.0
    print *, abs(i), abs(x)
    print *, mod(i, 3), mod(7, -3), mod(x, 2.0), mod(7.5d0, -d)
    print *, 10 * mod(i, 3), mod(i + 1, 4)
    print *, sign(5, i), sign(i, 0), sign(i, 2)
    print *, sign(2.0, x), sign(x, zero), sign(2.0, -zero)
    print *, max(i, 3), min(i, 3), max(1, i, 9, 4), min(1, i, 9, 4)
    print *, max(x, y, zero), min(x, y), max(1.0, d)

    ! konverzije i zaokruzivanje
    print *, real(i), dble(i), int(x), int(2.9), int(-2.9)
    y = 2.5
    print *, nint(y), nint(-y), floor(y), floor(-y), ceiling(y), ceiling(-y)

    ! nizovi
    do i = 0, 4
        k(i) = i * i - 3
    end do
    print *, size(k), size(g), size(g, 1), size(g, 2)
    print *, sum(k), maxval(k), minval(k)
    r(1) = 1.5
    r(2) = -2.25
    r(3) = 0.1
    print *, sum(r), maxval(r), minval(r)
    print *, sum(none), maxval(none), minval(none)
    print *, sum(empty), maxval(empty), minval(empty)
    call report(k, size(k))

    ! stringovi
    name = 'Ana'
    print *, len(name), len('Pera')
contains
    subroutine report(v, n)
        integer, intent(in) :: n
        integer, intent(in) :: v(n)
        print *, size(v), size(v, 1), sum(v), maxval(v), minval(v)
    end subroutine report
end program intrinsici

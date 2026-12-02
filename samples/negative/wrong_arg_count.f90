! expect: F2C2005
program p
    real :: x
    x = f(1.0, 2.0)
contains
    real function f(a)
        real :: a
        f = a
    end function f
end program p

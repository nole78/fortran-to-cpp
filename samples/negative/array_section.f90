! expect: F2C3003
program p
    integer :: v(5)
    v(1) = 1
    print *, v(2:4)
end program p

! expect: F2C3001
program p
    integer :: a
    common /blk/ a
    a = 1
end program p

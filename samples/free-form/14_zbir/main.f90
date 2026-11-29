! Cita n, pa n celih brojeva, i ispisuje njihov zbir
program zbir
    implicit none
    integer :: n, i, x, s
    read *, n
    s = 0
    do i = 1, n
        read *, x
        s = s + x
    end do
    print *, 'zbir =', s
end program zbir

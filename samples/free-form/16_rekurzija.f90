program rekurzija
    implicit none
    integer :: pozivi
    pozivi = 0
    print *, 'faktorijel(5) =', faktorijel(5)
    print *, 'poziva:', pozivi
    call odbrojavanje(3)
contains
    recursive function faktorijel(n) result(f)
        integer, intent(in) :: n
        integer :: f
        pozivi = pozivi + 1
        if (n <= 1) then
            f = 1
        else
            f = n * faktorijel(n - 1)
        end if
    end function faktorijel

    recursive subroutine odbrojavanje(n)
        integer, intent(in) :: n
        if (n == 0) return
        print *, 'ulaz', n
        call odbrojavanje(n - 1)
        print *, 'izlaz', n
    end subroutine odbrojavanje
end program rekurzija
